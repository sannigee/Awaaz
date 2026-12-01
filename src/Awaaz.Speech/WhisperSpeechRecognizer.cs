using System.Runtime.CompilerServices;
using Awaaz.Core;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace Awaaz.Speech;

/// <summary>Offline speech recognition with whisper.cpp (via Whisper.net). Uses the GPU through Vulkan when allowed.</summary>
/// <param name="beamSize">1 = greedy (fastest); larger values weigh several candidate sentences.</param>
/// <param name="prompt">Example text in the target style, steering spelling and punctuation.</param>
public sealed class WhisperSpeechRecognizer(bool useGpu, int gpuDevice, int threads, int beamSize = 1, string? prompt = null, bool flashAttention = true)
    : ISpeechRecognizer
{
    // Whisper encodes 50 audio frames per second and by default always encodes a full 30 s window
    // (1500 frames), even for a 3 s sentence. Encoding only the spoken length gave the same Urdu text
    // 2-3x faster in testing. Sizes are rounded up to a bucket so a processor can be reused.
    // Below ~10 s the model starts repeating itself or never stops on short clips, so that is the floor.
    private const int FramesPerSecond = 50;
    private const int MinAudioContext = 512;
    private const int MaxAudioContext = 1500;
    // Safety cap so a repetition loop ends quickly; generous for Urdu (~3-4 tokens per word, ~3 words/s).
    // Counted on the clip's own length (in steps of TokenCapStepSeconds), not on the window, which is at
    // least 10 s: a 3.8 s clip whose first reading looped ("ییییی…" until the cap, then read again by
    // whisper.cpp) took 4.1 s with the window's 150 tokens and 2.1 s with a cap fitting its length.
    private const int MaxTokensPerSecond = 15;
    private const int TokenCapStepSeconds = 2;
    private const int TokenCapMargin = 16;
    private const int AudioContextBucket = 128;
    private const int AudioContextMargin = 64;

    private readonly SemaphoreSlim _lock = new(1, 1);
    // Each processor holds its own working buffers (about 70-90 MB each for the turbo model in testing),
    // one per audio length bucket, so only the most recently used few are kept.
    private const int MaxCachedProcessors = 2;

    private readonly Dictionary<(string Language, int AudioContext, int MaxTokens, bool NoLatin), (WhisperProcessor Processor, long LastUsed)> _processors = [];

    // Languages written in another script. When one of these comes back with English letters (e.g. "جناب"
    // written as "Gee APP"), the model took the sound for English, so the clip is read again with every
    // token that contains an English letter blocked. Special tokens ("[_EOT_]", timestamps...) are named
    // "[_...]" in whisper.cpp and must stay allowed, or the model could never end a sentence.
    private static readonly HashSet<string> NonLatinLanguages = ["ur", "ar", "fa", "ps", "sd", "hi"];
    private const string LatinTokens = @"(?!\[_)[\s\S]*[A-Za-z][\s\S]*";

    /// <summary>Read a clip again without English letters when they come out in a non-Latin language (on by default).</summary>
    public bool RetryLatin { get; init; } = true;

    /// <summary>How many clips had to be read again because English letters came out (for testing).</summary>
    public int LatinRetries { get; private set; }
    private long _uses;
    private WhisperFactory? _factory;

    /// <summary>
    /// Load the GPU-capable native runtime even when this model runs on the CPU, so a model loaded later
    /// in the same process (e.g. for "more accurate") can still use the graphics card.
    /// </summary>
    public bool LoadGpuRuntime { get; init; }

    public bool IsLoaded => _factory is not null;

    public string? Backend { get; private set; }

    public async Task LoadAsync(string modelPath, CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_factory is not null) return;

            // The native runtime is chosen once per process, by the first model loaded. The Vulkan runtime
            // also contains the CPU backend, so a later model can still run on the CPU (UseGpu = false).
            if (RuntimeOptions.LoadedLibrary is null)
            {
                RuntimeOptions.RuntimeLibraryOrder = useGpu || LoadGpuRuntime
                    ? [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu]
                    : [RuntimeLibrary.Cpu];
            }

            var options = new WhisperFactoryOptions { UseGpu = useGpu, GpuDevice = gpuDevice, UseFlashAttention = flashAttention };
            _factory = await Task.Run(() => WhisperFactory.FromPath(modelPath, options), cancellationToken);
            Backend = useGpu ? RuntimeOptions.LoadedLibrary?.ToString() : "Cpu";
        }
        finally
        {
            _lock.Release();
        }
    }

    public IAsyncEnumerable<string> TranscribeAsync(
        float[] samples, string languageCode, CancellationToken cancellationToken = default) =>
        TranscribeAsync(samples, languageCode, AudioContextFor(samples.Length), cancellationToken);

    // A window shrunk to the clip often made Whisper stop early on sentences read together (a 6.8 s passage
    // of three sentences came out as two words), and it read FLEURS Urdu less accurately: Urdu accurate light
    // got 15.9% of words wrong with it, 14.7% with twice the length, 13.8% with the whole 30 s window, which
    // took 2.5x as long. Passages get 1.5x their length (no words lost in testing); "most accurate" gets the
    // whole window.
    private const double PassageWindowScale = 1.5;
    private const int MinPassageAudioContext = 768;

    public IAsyncEnumerable<string> TranscribePassageAsync(
        float[] samples, string languageCode, bool mostAccurate, CancellationToken cancellationToken = default)
    {
        int frames = (int)Math.Ceiling((double)samples.Length / IAudioRecorder.SampleRate * FramesPerSecond * PassageWindowScale);
        int audioContext = mostAccurate ? MaxAudioContext
            : Math.Clamp((frames + AudioContextBucket - 1) / AudioContextBucket * AudioContextBucket, MinPassageAudioContext, MaxAudioContext);
        return TranscribeAsync(samples, languageCode, audioContext, cancellationToken);
    }

    private async IAsyncEnumerable<string> TranscribeAsync(
        float[] samples, string languageCode, int audioContext, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            int seconds = (int)Math.Ceiling((double)samples.Length / IAudioRecorder.SampleRate / TokenCapStepSeconds) * TokenCapStepSeconds;
            int maxTokens = Math.Min(audioContext / FramesPerSecond * MaxTokensPerSecond, seconds * MaxTokensPerSecond + TokenCapMargin);
            if (!RetryLatin || !NonLatinLanguages.Contains(languageCode))
            {
                await foreach (string text in ReadAsync(languageCode, audioContext, maxTokens, noLatin: false, samples, cancellationToken))
                    yield return text;
                yield break;
            }

            // Collected first: if English letters appear, the whole clip is read again.
            var texts = new List<string>();
            await foreach (string text in ReadAsync(languageCode, audioContext, maxTokens, noLatin: false, samples, cancellationToken))
                texts.Add(text);
            if (texts.Any(HasLatinLetters))
            {
                LatinRetries++;
                texts.Clear();
                await foreach (string text in ReadAsync(languageCode, audioContext, maxTokens, noLatin: true, samples, cancellationToken))
                    texts.Add(text);
            }
            foreach (string text in texts)
                yield return text;
        }
        finally
        {
            _lock.Release();
        }
    }

    private async IAsyncEnumerable<string> ReadAsync(string languageCode, int audioContext, int maxTokens, bool noLatin,
        float[] samples, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var processor = await GetProcessorAsync(languageCode, audioContext, maxTokens, noLatin);
        await foreach (var segment in processor.ProcessAsync(samples, cancellationToken))
        {
            string text = TextCleanup.Clean(segment.Text);
            if (!IsHallucination(text))
                yield return text;
        }
    }

    private static bool HasLatinLetters(string text) => text.Any(char.IsAsciiLetter);

    // Whisper was trained on subtitles, so on noise it tends to "hear" captions like these. Only phrases
    // a user would not dictate on their own are listed; e.g. "شکریہ" stays, since people do say it.
    private static readonly HashSet<string> KnownHallucinations =
    [
        "موسیقی", "موسیقی۔", "سبسکرائب کریں", "Thanks for watching!",
    ];

    private static bool IsHallucination(string text)
    {
        string t = text.Trim();
        if (t.Length == 0) return true;
        // Sound tags such as [Music], (applause), *laughs*, ♪.
        if ((t[0] is '[' or '(' or '*' or '♪') && (t[^1] is ']' or ')' or '*' or '♪')) return true;
        return KnownHallucinations.Contains(t);
    }

    private static int AudioContextFor(int sampleCount)
    {
        int frames = (int)Math.Ceiling((double)sampleCount / IAudioRecorder.SampleRate * FramesPerSecond) + AudioContextMargin;
        int bucketed = (frames + AudioContextBucket - 1) / AudioContextBucket * AudioContextBucket;
        return Math.Clamp(bucketed, MinAudioContext, MaxAudioContext);
    }

    private async ValueTask<WhisperProcessor> GetProcessorAsync(string languageCode, int audioContext, int maxTokens, bool noLatin)
    {
        if (_factory is null) throw new InvalidOperationException("Load a model before transcribing.");

        var key = (languageCode, audioContext, maxTokens, noLatin);
        if (_processors.TryGetValue(key, out var cached))
        {
            _processors[key] = (cached.Processor, ++_uses);
            return cached.Processor;
        }

        while (_processors.Count >= MaxCachedProcessors)
        {
            var oldest = _processors.MinBy(p => p.Value.LastUsed);
            _processors.Remove(oldest.Key);
            await oldest.Value.Processor.DisposeAsync();
        }

        {
            var builder = _factory.CreateBuilder()
                .WithThreads(threads)
                .WithAudioContextSize(audioContext)
                .WithMaxTokensPerSegment(maxTokens)
                // whisper.cpp re-reads a segment (up to 5 times) when it is unsure (low log-probability)
                // or when it is looping (low entropy). The "unsure" retries multiplied the time on
                // Urdu and rarely helped, so only the loop check is kept: it stops a sentence being
                // written several times.
                .WithLogProbThreshold(float.MinValue)
                // Each utterance is read on its own. By default whisper.cpp feeds the previous
                // utterance's text back in as a prompt, and the model then sometimes writes that earlier
                // sentence again (seen in testing: one sentence written three times).
                .WithNoContext();
            if (beamSize > 1)
                builder = builder.WithBeamSearchSamplingStrategy(beam => beam.WithBeamSize(beamSize));
            if (!string.IsNullOrWhiteSpace(prompt))
                builder = builder.WithPrompt(prompt);
            if (noLatin)
                builder = builder.WithSuppressRegex(LatinTokens);
            builder = languageCode == SpeechLanguage.AutoDetectCode
                ? builder.WithLanguageDetection()
                : builder.WithLanguage(languageCode);
            var processor = builder.Build();
            _processors[key] = (processor, ++_uses);
            return processor;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _lock.WaitAsync();
        try
        {
            foreach (var (processor, _) in _processors.Values)
                await processor.DisposeAsync();
            _processors.Clear();
            _factory?.Dispose();
            _factory = null;
        }
        finally
        {
            _lock.Release();
        }
    }
}
