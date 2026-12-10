using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Awaaz.Core;

/// <summary>Keeps small secrets (an API key) for this user on this device, protected by the platform.</summary>
public interface ISecretStore
{
    string? Get(string name);

    /// <summary>Stores <paramref name="value"/>; null or empty removes it.</summary>
    void Set(string name, string? value);
}

/// <summary>
/// Why reading speech online (or asking Gemini anything) did not work; the app then reads it on this computer.
/// <see cref="Unreachable"/>: Gemini could not be reached at all (no internet), rather than refusing.
/// </summary>
public sealed class OnlineSpeechException(string message, Exception? inner = null, bool unreachable = false)
    : Exception(message, inner)
{
    public bool Unreachable { get; } = unreachable;
}

/// <summary>
/// Online speech recognition through Google's Gemini API, with the user's own API key: used instead of the
/// accurate model on this computer to correct each sentence when the user turns on online dictation and the
/// internet is there. Bigger models understand unclear audio (a far or dull microphone) and English words mixed
/// into Urdu better. The audio of each sentence is sent to Google, so it is off unless the user turns it on.
/// After an error (no internet, the free limit reached) it pauses for a while, so sentences are not held up
/// waiting for it; the app reads them on this computer meanwhile.
/// </summary>
public sealed class OnlineSpeech(HttpClient http, ISecretStore secrets)
{
    public const string KeyName = "gemini-api-key";

    /// <summary>
    /// Google's alias for its newest Flash model (moved to each new release, announced two weeks ahead), so the
    /// app keeps working when older models are retired. <see cref="CheckKeyAsync"/> picks another if it is gone.
    /// </summary>
    public const string DefaultModel = "gemini-flash-latest";

    private const string Api = "https://generativelanguage.googleapis.com/v1beta/";
    private static readonly TimeSpan NetworkPause = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LimitPause = TimeSpan.FromSeconds(60);

    private string? _key;
    private bool _keyRead;
    private DateTime _pausedUntil = DateTime.MinValue;
    private bool _sendThinkingLevel = true;

    public string Name => "Gemini";

    /// <summary>The Gemini model; set from the settings.</summary>
    public string Model { get; set; } = DefaultModel;

    public bool HasKey => Key is { Length: > 0 };

    /// <summary>Why the last request failed, while reading online is paused; null when it works.</summary>
    public string? Problem { get; private set; }

    /// <summary>A key is set and reading online is not paused after an error.</summary>
    public bool Available => HasKey && DateTime.UtcNow >= _pausedUntil;

    private string? Key
    {
        get
        {
            if (!_keyRead) (_key, _keyRead) = (secrets.Get(KeyName), true);
            return _key;
        }
    }

    public void SetKey(string? key)
    {
        key = key?.Trim();
        secrets.Set(KeyName, string.IsNullOrEmpty(key) ? null : key);
        (_key, _keyRead) = (string.IsNullOrEmpty(key) ? null : key, true);
        _pausedUntil = DateTime.MinValue;
        Problem = null;
    }

    /// <summary>
    /// Tries <paramref name="key"/> with a moment of silence: null if it works, otherwise what is wrong. When the
    /// model is not available (retired), picks the newest Flash model the key can use and returns it in
    /// <paramref name="model"/>.
    /// </summary>
    public async Task<(string? Problem, string Model)> CheckKeyAsync(string key, string model, CancellationToken cancellationToken = default)
    {
        key = key.Trim();
        try
        {
            await TranscribeWithAsync(key, model, new float[IAudioRecorder.SampleRate / 2], SpeechLanguage.Urdu.Code, cancellationToken);
            return (null, model);
        }
        catch (OnlineSpeechException ex) when (ex.InnerException is ModelMissingException)
        {
            string? other = await NewestFlashModelAsync(key, cancellationToken);
            if (other is null) return ($"The model {model} is not available, and no other Flash model was found for this key.", model);
            try
            {
                await TranscribeWithAsync(key, other, new float[IAudioRecorder.SampleRate / 2], SpeechLanguage.Urdu.Code, cancellationToken);
                return (null, other);
            }
            catch (OnlineSpeechException again)
            {
                return (again.Message, model);
            }
        }
        catch (OnlineSpeechException ex)
        {
            return (ex.Message, model);
        }
    }

    /// <summary>Checks the saved key as <see cref="CheckKeyAsync"/> does; clears a pause after an error if it works.</summary>
    public async Task<(string? Problem, string Model)> CheckSavedKeyAsync(CancellationToken cancellationToken = default)
    {
        if (Key is not { Length: > 0 } key) return ("No Gemini API key is set.", Model);
        var result = await CheckKeyAsync(key, Model, cancellationToken);
        if (result.Problem is null)
        {
            _pausedUntil = DateTime.MinValue;
            Problem = null;
        }
        return result;
    }

    /// <summary>Reads 16 kHz mono speech in the given language and returns its text (empty if nobody speaks).</summary>
    public async Task<string> TranscribeAsync(float[] samples, string languageCode, CancellationToken cancellationToken)
    {
        if (Key is not { Length: > 0 } key) throw new OnlineSpeechException("No Gemini API key is set.");
        try
        {
            string text = await TranscribeWithAsync(key, Model, samples, languageCode, cancellationToken);
            Problem = null;
            return text;
        }
        catch (OnlineSpeechException ex)
        {
            Problem = ex.Message;
            _pausedUntil = DateTime.UtcNow + (ex.InnerException is LimitException ? LimitPause : NetworkPause);
            throw;
        }
    }

    /// <summary>
    /// Asks Gemini a text-only question with the saved key (used to translate), and returns its answer as it is.
    /// Does not pause online dictation when it fails.
    /// </summary>
    public async Task<string> GenerateTextAsync(string prompt, CancellationToken cancellationToken)
    {
        if (Key is not { Length: > 0 } key) throw new OnlineSpeechException("No Gemini API key is set.");
        return await AskAsync(key, Model, [new JsonObject { ["text"] = prompt }], clean: false, cancellationToken);
    }

    /// <summary>Whether Gemini's server can be reached over the internet now. Sends nothing to the model.</summary>
    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, Api);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return true;   // any answer at all means it can be reached
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private Task<string> TranscribeWithAsync(string key, string model, float[] samples, string languageCode, CancellationToken cancellationToken)
    {
        var language = SpeechLanguage.FromCode(languageCode);
        string prompt = language == SpeechLanguage.Urdu ? UrduPrompt : string.Format(OtherPrompt, language.EnglishName);
        JsonObject[] parts =
        [
            new JsonObject { ["text"] = prompt },
            new JsonObject
            {
                ["inline_data"] = new JsonObject { ["mime_type"] = "audio/wav", ["data"] = Convert.ToBase64String(Wav(samples)) },
            },
        ];
        return AskAsync(key, model, parts, clean: true, cancellationToken);
    }

    private async Task<string> AskAsync(string key, string model, JsonObject[] parts, bool clean, CancellationToken cancellationToken)
    {
        try
        {
            return await RequestAsync(key, model, parts, _sendThinkingLevel, clean, cancellationToken);
        }
        catch (OnlineSpeechException ex) when (_sendThinkingLevel && ex.InnerException is BadRequestException bad &&
                                               bad.Message.Contains("thinking", StringComparison.OrdinalIgnoreCase))
        {
            // Older models do not take the thinking level; ask without it from now on.
            _sendThinkingLevel = false;
            return await RequestAsync(key, model, parts, false, clean, cancellationToken);
        }
    }

    // Verbatim text in Urdu script, with the spoken punctuation words kept as words so the app's own voice
    // commands turn them into marks (as with the models on this computer).
    private const string UrduPrompt =
        "Transcribe the speech in this audio exactly as it is spoken. The speaker speaks Urdu, sometimes with " +
        "English words mixed in. Write everything in Urdu script, including the English words, the way Urdu " +
        "speakers write them. Add ordinary Urdu punctuation (۔ ، ؟). If the speaker says punctuation words such " +
        "as «فل سٹاپ», «کوما», «سوالیہ نشان», «نئی لائن» or «نیا پیراگراف», write them as words, not as marks. " +
        "Do not translate, summarize, correct the grammar or add anything. Reply with the transcript only. If " +
        "nobody speaks, reply with nothing.";

    private const string OtherPrompt =
        "Transcribe the speech in this audio exactly as it is spoken. The language is {0}; write it in its usual " +
        "script, with ordinary punctuation. If the speaker says punctuation words such as \"full stop\", \"comma\", " +
        "\"question mark\" or \"new line\", write them as words, not as marks. Do not translate, summarize or add " +
        "anything. Reply with the transcript only. If nobody speaks, reply with nothing.";

    private async Task<string> RequestAsync(string key, string model, JsonObject[] parts, bool thinkingLevel, bool clean, CancellationToken cancellationToken)
    {
        var generation = new JsonObject();
        // Transcribing and translating need little reasoning; a low level answers sooner.
        if (thinkingLevel) generation["thinkingConfig"] = new JsonObject { ["thinkingLevel"] = "low" };
        var body = new JsonObject
        {
            // Copies, so a request that is asked again (without the thinking level) can use the same parts.
            ["contents"] = new JsonArray(new JsonObject
            {
                ["parts"] = new JsonArray(parts.Select(p => (JsonNode)p.DeepClone()).ToArray()),
            }),
            ["generationConfig"] = generation,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Api}models/{Uri.EscapeDataString(model)}:generateContent")
        {
            Content = JsonContent.Create(body),
        };
        request.Headers.Add("x-goog-api-key", key);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new OnlineSpeechException("Gemini could not be reached (no internet?).", ex, unreachable: true);
        }

        using (response)
        {
            string json = await response.Content.ReadAsStringAsync(cancellationToken);
            if (!response.IsSuccessStatusCode) throw Failure(response.StatusCode, json);
            string text = ReadText(json);
            return clean ? TextCleanup.Clean(text).Trim() : text.Trim();
        }
    }

    private static string ReadText(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out var reason))
            throw new OnlineSpeechException($"Gemini declined this audio ({reason.GetString()}).");
        if (!root.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0) return string.Empty;
        var text = new StringBuilder();
        if (candidates[0].TryGetProperty("content", out var content) && content.TryGetProperty("parts", out var parts))
            foreach (var part in parts.EnumerateArray())
            {
                // Thought summaries, if a model sends them, are not the transcript.
                if (part.TryGetProperty("thought", out var thought) && thought.ValueKind == JsonValueKind.True) continue;
                if (part.TryGetProperty("text", out var t)) text.Append(t.GetString());
            }
        return text.ToString();
    }

    private static OnlineSpeechException Failure(HttpStatusCode status, string json)
    {
        string message = "";
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var m))
                message = m.GetString() ?? "";
        }
        catch (JsonException)
        {
        }
        return (int)status switch
        {
            400 when message.Contains("API key", StringComparison.OrdinalIgnoreCase) =>
                new OnlineSpeechException("The Gemini API key is not valid.", new BadRequestException(message)),
            400 => new OnlineSpeechException($"Gemini did not accept the request: {message}", new BadRequestException(message)),
            401 or 403 => new OnlineSpeechException("The Gemini API key is not allowed to use Gemini (wrong or restricted key).", new BadRequestException(message)),
            404 => new OnlineSpeechException($"The Gemini model is not available: {message}", new ModelMissingException(message)),
            429 => new OnlineSpeechException("Gemini's limit for this key is reached for now; the text is corrected on this computer meanwhile.", new LimitException(message)),
            _ => new OnlineSpeechException($"Gemini had a problem ({(int)status}). {message}".Trim(), new LimitException(message)),
        };
    }

    // The newest model with "flash" in its name that can generate content, as listed for this key.
    private async Task<string?> NewestFlashModelAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}models?pageSize=200");
            request.Headers.Add("x-goog-api-key", key);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;
            var list = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
            return list?["models"]?.AsArray()
                .Select(m => (Name: ((string?)m?["name"])?.Replace("models/", ""), Methods: m?["supportedGenerationMethods"]?.AsArray()))
                .Where(m => m.Name is not null && m.Name.Contains("flash", StringComparison.OrdinalIgnoreCase) &&
                            !m.Name.Contains("lite", StringComparison.OrdinalIgnoreCase) &&
                            !m.Name.Contains("image", StringComparison.OrdinalIgnoreCase) &&
                            !m.Name.Contains("tts", StringComparison.OrdinalIgnoreCase) &&
                            !m.Name.Contains("live", StringComparison.OrdinalIgnoreCase) &&
                            m.Methods?.Any(x => (string?)x == "generateContent") == true)
                .Select(m => m.Name!)
                .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return null;
        }
    }

    private static byte[] Wav(float[] samples)
    {
        using var stream = new MemoryStream(44 + samples.Length * 2);
        using (var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            int dataBytes = samples.Length * 2;
            writer.Write("RIFF"u8);
            writer.Write(36 + dataBytes);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(IAudioRecorder.SampleRate);
            writer.Write(IAudioRecorder.SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write("data"u8);
            writer.Write(dataBytes);
            foreach (float s in samples) writer.Write((short)Math.Clamp(s * 32767f, short.MinValue, short.MaxValue));
        }
        return stream.ToArray();
    }

    private sealed class BadRequestException(string message) : Exception(message);
    private sealed class ModelMissingException(string message) : Exception(message);
    private sealed class LimitException(string message) : Exception(message);
}
