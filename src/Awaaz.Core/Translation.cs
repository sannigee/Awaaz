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

/// <summary>Progress of a translation: sentences done, sentences in all, and the text translated so far.</summary>
public sealed record TranslationProgress(int Done, int Total, string Text);

/// <summary>
/// Urdu to English translation on this device. The model is downloaded on first use, loaded when needed and
/// unloaded again after a few idle minutes, so the app stays light the rest of the time.
/// </summary>
public sealed class TranslationService(ModelStore models, TranslatorFactory createTranslator)
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromMinutes(3);

    // Sentences are translated one by one: the model was trained on sentences and gets worse on long passages.
    // Dictated text often has no full stops, so very long stretches are cut at commas, then by word count.
    private const int MaxSentenceWords = 50;
    private const int ChunkWords = 35;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private ITranslator? _translator;
    private CancellationTokenSource? _unload;

    public TranslationModel Model => TranslationModel.UrduToEnglish;

    public bool IsDownloaded => models.IsDownloaded(Model);

    public Task DownloadAsync(IProgress<double>? progress, CancellationToken cancellationToken) =>
        models.DownloadAsync(Model, progress, cancellationToken);

    /// <summary>
    /// Translates Urdu text into English, sentence by sentence, keeping its line breaks. Runs on a background
    /// thread; <paramref name="progress"/> gets the text translated so far after each sentence.
    /// </summary>
    public Task<string> TranslateAsync(string text, IProgress<TranslationProgress>? progress, CancellationToken cancellationToken) =>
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
