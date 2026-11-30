using System.Text;
using System.Text.RegularExpressions;

namespace Awaaz.Core;

/// <summary>Offline translation engine for one language pair.</summary>
public interface ITranslator : IDisposable
{
    /// <summary>Translates one sentence.</summary>
    string Translate(string sentence, CancellationToken cancellationToken = default);
}

/// <summary>Loads a translator from a downloaded model folder, using this many CPU threads.</summary>
public delegate ITranslator TranslatorFactory(string modelDirectory, int threads);

/// <summary>A translation service on the internet. The text is sent to it.</summary>
public interface IOnlineTranslator
{
    /// <summary>The service's name, shown to the user.</summary>
    string Name { get; }

    /// <summary>The most text sent in one request.</summary>
    int MaxCharacters { get; }

    /// <summary>
    /// Translates text of at most <see cref="MaxCharacters"/> between two language codes ("ur", "en"; the source
    /// may be <see cref="TranslationService.OnlineDetect"/>), keeping its line breaks. Throws
    /// <see cref="OnlineTranslationException"/> when the service cannot be used now.
    /// </summary>
    Task<string> TranslateAsync(string text, string from, string to, CancellationToken cancellationToken);
}

/// <summary>The online translation service could not be reached or refused; the message says why, for the user.</summary>
public sealed class OnlineTranslationException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Which way text is translated.</summary>
public enum TranslationDirection
{
    UrduToEnglish,
    EnglishToUrdu,
}

public static class TranslationDirectionExtensions
{
    public static string ToCode(this TranslationDirection direction) =>
        direction == TranslationDirection.UrduToEnglish ? "en" : "ur";

    public static TranslationDirection Reversed(this TranslationDirection direction) =>
        direction == TranslationDirection.UrduToEnglish ? TranslationDirection.EnglishToUrdu : TranslationDirection.UrduToEnglish;
}

/// <summary>One file of a model that is made of several files.</summary>
public sealed record ModelFile(string Name, string Url, long Bytes);

/// <summary>A translation model: several files kept together in one folder.</summary>
public sealed record TranslationModel(string Key, string DisplayName, string Directory, IReadOnlyList<ModelFile> Files)
{
    public int SizeMb => (int)Math.Ceiling(Files.Sum(f => f.Bytes) / (1024.0 * 1024.0));

    // File names the Marian translator expects (Awaaz.Translation).
    public const string EncoderFile = "encoder_model_quantized.onnx";
    public const string DecoderFile = "decoder_model_merged_quantized.onnx";
    public const string SourcePiecesFile = "source.spm";
    public const string VocabularyFile = "vocab.json";

    // An int8 ONNX export of Helsinki-NLP/opus-mt-ur-en (OPUS-MT, Apache-2.0), made by a third party for
    // Transformers.js. Pinned to one commit, so the files cannot change under the app.
    private const string OpusMtUrEn = "https://huggingface.co/fintutto/opus-mt-ur-en/resolve/034699e40224e00356cbacc7497472ed6c1082eb/";

    /// <summary>
    /// Urdu to English, OPUS-MT (Marian, 77M parameters). About 0.1-0.3 s per sentence on a laptop CPU and
    /// about 300 MB of memory. Good on plain and news-like sentences; it gets some everyday phrases wrong.
    /// </summary>
    public static readonly TranslationModel UrduToEnglish = new(
        "opus-mt-ur-en", "Urdu → English (OPUS-MT)", "opus-mt-ur-en",
        [
            new(EncoderFile, OpusMtUrEn + "onnx/encoder_model_quantized.onnx", 51_376_030),
            new(DecoderFile, OpusMtUrEn + "onnx/decoder_model_merged_quantized.onnx", 90_745_525),
            new(SourcePiecesFile, OpusMtUrEn + "source.spm", 847_832),
            new(VocabularyFile, OpusMtUrEn + "vocab.json", 2_031_496),
        ]);
}

/// <summary>Progress of a translation: pieces done, pieces in all, and the text translated so far.</summary>
public sealed record TranslationProgress(int Done, int Total, string Text);

/// <summary>A finished translation, which engine made it, and anything the user should know about it.</summary>
public sealed record TranslationResult(string Text, bool Online, string? Note = null);

/// <summary>
/// Urdu ⇄ English translation, online (more accurate, both ways) or on this device (Urdu to English only).
/// The offline model is downloaded on first use, loaded when needed and unloaded again after a few idle
/// minutes, so the app stays light the rest of the time.
/// </summary>
public sealed class TranslationService(ModelStore models, TranslatorFactory createTranslator, IOnlineTranslator online)
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromMinutes(3);

    /// <summary>Source language code that asks the online service to detect the language.</summary>
    public const string OnlineDetect = "auto";

    // Sentences are translated one by one: the model was trained on sentences and gets worse on long passages.
    // Dictated text often has no full stops, so very long stretches are cut at commas, then by word count.
    private const int MaxSentenceWords = 50;
    private const int ChunkWords = 35;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private ITranslator? _translator;
    private CancellationTokenSource? _unload;

    /// <summary>The offline model (Urdu to English).</summary>
    public TranslationModel Model => TranslationModel.UrduToEnglish;

    /// <summary>The online service's name.</summary>
    public string OnlineName => online.Name;

    public bool IsDownloaded => models.IsDownloaded(Model);

    /// <summary>Whether this direction can be translated on this device, without the internet.</summary>
    public static bool WorksOffline(TranslationDirection direction) => direction == TranslationDirection.UrduToEnglish;

    public Task DownloadAsync(IProgress<double>? progress, CancellationToken cancellationToken) =>
        models.DownloadAsync(Model, progress, cancellationToken);

    /// <summary>
    /// Translates text, keeping its line breaks. Online, it is sent to the online service; when that cannot
    /// be reached and the offline model is on this device, Urdu is translated offline instead (the result says
    /// so). <paramref name="progress"/> gets the text translated so far after each piece.
    /// </summary>
    public async Task<TranslationResult> TranslateAsync(
        string text, TranslationDirection direction, bool useOnline,
        IProgress<TranslationProgress>? progress, CancellationToken cancellationToken)
    {
        if (!useOnline)
        {
            if (!WorksOffline(direction))
                throw new InvalidOperationException("English to Urdu works online only.");
            return new TranslationResult(await TranslateOfflineAsync(text, progress, cancellationToken), Online: false);
        }

        try
        {
            return new TranslationResult(await TranslateOnlineAsync(text, direction, progress, cancellationToken), Online: true);
        }
        catch (OnlineTranslationException ex) when (WorksOffline(direction) && IsDownloaded)
        {
            string english = await TranslateOfflineAsync(text, progress, cancellationToken);
            return new TranslationResult(english, Online: false, $"{ex.Message} So it was translated on this computer instead, which is less accurate.");
        }
    }

    private async Task<string> TranslateOnlineAsync(
        string text, TranslationDirection direction, IProgress<TranslationProgress>? progress, CancellationToken cancellationToken)
    {
        var pieces = SplitForOnline(text, online.MaxCharacters);
        int total = pieces.Count(p => !string.IsNullOrWhiteSpace(p.Text)), done = 0;
        var result = new StringBuilder();
        foreach (var (piece, before) in pieces)
        {
            result.Append(before);
            if (string.IsNullOrWhiteSpace(piece))
            {
                result.Append(piece);
                continue;
            }
            // The service may drop blank lines at the start or end of what it is sent, so they are kept here.
            string core = piece.Trim('\n');
            int leading = piece.Length - piece.TrimStart('\n').Length;
            int trailing = piece.Length - piece.TrimEnd('\n').Length;
            // The service detects the language it is given, so Urdu written in English letters ("aap kaise
            // hain") works too, in both directions.
            string translated = await online.TranslateAsync(core, OnlineDetect, direction.ToCode(), cancellationToken);
            result.Append('\n', leading).Append(translated.Trim('\n')).Append('\n', trailing);
            progress?.Report(new TranslationProgress(++done, total, result.ToString()));
        }
        return result.ToString();
    }

    /// <summary>
    /// Cuts text into pieces of at most <paramref name="maxCharacters"/> for an online service: whole lines
    /// where they fit, otherwise a long line at sentence ends, then at spaces. Each piece comes with what goes
    /// before its translation ("" for the first, "\n" for a new line, " " inside a long line).
    /// </summary>
    public static List<(string Text, string Before)> SplitForOnline(string text, int maxCharacters)
    {
        var pieces = new List<(string Text, string Before)>();
        var group = new StringBuilder();
        bool inGroup = false;

        string NextBefore(string separator) => pieces.Count == 0 ? "" : separator;

        void FlushGroup()
        {
            if (!inGroup) return;
            pieces.Add((group.ToString(), NextBefore("\n")));
            group.Clear();
            inGroup = false;
        }

        foreach (string line in text.Replace("\r\n", "\n").Split('\n'))
        {
            if (line.Length > maxCharacters)
            {
                FlushGroup();
                bool firstPart = true;
                foreach (string part in SplitLongLine(line, maxCharacters))
                {
                    pieces.Add((part, NextBefore(firstPart ? "\n" : " ")));
                    firstPart = false;
                }
                continue;
            }
            if (inGroup && group.Length + 1 + line.Length > maxCharacters) FlushGroup();
            if (inGroup) group.Append('\n');
            group.Append(line);
            inGroup = true;
        }
        FlushGroup();
        return pieces;
    }

    private static IEnumerable<string> SplitLongLine(string line, int maxCharacters)
    {
        var part = new StringBuilder();
        foreach (string sentence in Regex.Split(line.Trim(), @"(?<=[۔؟!?.])\s+"))
        {
            foreach (string bit in sentence.Length <= maxCharacters ? [sentence] : SplitAtSpaces(sentence, maxCharacters))
            {
                if (part.Length > 0 && part.Length + 1 + bit.Length > maxCharacters)
                {
                    yield return part.ToString();
                    part.Clear();
                }
                if (part.Length > 0) part.Append(' ');
                part.Append(bit);
            }
        }
        if (part.Length > 0) yield return part.ToString();
    }

    private static IEnumerable<string> SplitAtSpaces(string sentence, int maxCharacters)
    {
        for (int at = 0; at < sentence.Length;)
        {
            int take = Math.Min(maxCharacters, sentence.Length - at);
            if (at + take < sentence.Length)
            {
                int space = sentence.LastIndexOf(' ', at + take - 1, take);
                if (space > at) take = space - at;
            }
            string bit = sentence.Substring(at, take).Trim();
            if (bit.Length > 0) yield return bit;
            at += take;
        }
    }

    /// <summary>Urdu to English on this device, sentence by sentence, on a background thread.</summary>
    private Task<string> TranslateOfflineAsync(string text, IProgress<TranslationProgress>? progress, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            var lines = text.Replace("\r\n", "\n").Split('\n').Select(SplitSentences).ToList();
            int total = lines.Sum(l => l.Count), done = 0;
            if (total == 0) return string.Empty;

            await _lock.WaitAsync(cancellationToken);
            try
            {
                _unload?.Cancel();
                _translator ??= createTranslator(models.GetDirectory(Model), Math.Max(1, Environment.ProcessorCount / 2));

                var result = new StringBuilder();
                foreach (var (sentences, index) in lines.Select((l, i) => (l, i)))
                {
                    if (index > 0) result.Append('\n');
                    foreach (var sentence in sentences)
                    {
                        string english = _translator.Translate(sentence, cancellationToken);
                        if (english.Length > 0 && result.Length > 0 && result[^1] != '\n') result.Append(' ');
                        result.Append(english);
                        progress?.Report(new TranslationProgress(++done, total, result.ToString()));
                    }
                }
                return result.ToString();
            }
            finally
            {
                ScheduleUnload();
                _lock.Release();
            }
        }, cancellationToken);

    /// <summary>Splits one line into sentences short enough to translate well.</summary>
    public static List<string> SplitSentences(string line)
    {
        var sentences = new List<string>();
        // A sentence ends at an Urdu or Latin full stop, question or exclamation mark followed by a space.
        foreach (string sentence in Regex.Split(line.Trim(), @"(?<=[۔؟!?.])\s+"))
        {
            if (sentence.Length == 0) continue;
            if (WordCount(sentence) <= MaxSentenceWords)
            {
                sentences.Add(sentence);
                continue;
            }
            foreach (string clause in Regex.Split(sentence, @"(?<=[،,؛;])\s+"))
            {
                var words = clause.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (int at = 0; at < words.Length;)
                {
                    // The last piece may be a little longer, so no tiny piece is left over at the end.
                    int take = words.Length - at <= MaxSentenceWords ? words.Length - at : ChunkWords;
                    sentences.Add(string.Join(' ', words, at, take));
                    at += take;
                }
            }
        }
        return sentences;
    }

    private static int WordCount(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private void ScheduleUnload()
    {
        var cancel = new CancellationTokenSource();
        Interlocked.Exchange(ref _unload, cancel)?.Cancel();
        _ = Task.Delay(KeepAlive, cancel.Token).ContinueWith(async t =>
        {
            if (t.IsCanceled) return;
            await _lock.WaitAsync();
            try
            {
                if (cancel.IsCancellationRequested) return;
                _translator?.Dispose();
                _translator = null;
            }
            finally
            {
                _lock.Release();
            }
        }, TaskScheduler.Default);
    }
}
