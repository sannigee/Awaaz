using System.Text;

namespace Awaaz.Core;

/// <summary>Turns Urdu text into speech on this device.</summary>
public interface IUrduSynthesizer : IDisposable
{
    /// <summary>Samples per second of what <see cref="Synthesize"/> returns.</summary>
    int SampleRate { get; }

    /// <summary>The spoken text as samples from -1 to 1; empty when nothing in it can be said.</summary>
    float[] Synthesize(string text, CancellationToken cancellationToken = default);
}

/// <summary>Loads a synthesizer from a downloaded voice folder, using this many CPU threads.</summary>
public delegate IUrduSynthesizer UrduSynthesizerFactory(string modelDirectory, int threads);

/// <summary>An Urdu voice: its files, kept together in one folder.</summary>
public sealed record VoiceModel(string Key, string DisplayName, string Directory, IReadOnlyList<ModelFile> Files)
    : IFolderModel
{
    public int SizeMb => (int)Math.Ceiling(Files.Sum(f => f.Bytes) / (1024.0 * 1024.0));

    // File names the synthesizer expects (Awaaz.Translation, MmsVoice).
    public const string ModelFile = "model.onnx";
    public const string TokensFile = "tokens.txt";

    // Meta's MMS text-to-speech for Urdu in Urdu script (facebook/mms-tts-urd-script_arabic, VITS, CC BY-NC 4.0:
    // free use only), as exported to ONNX for sherpa-onnx by a third party (willwade/mms-tts-multilingual-models-onnx).
    // Pinned to one commit, so the files cannot change under the app.
    private const string MmsUrdu = "https://huggingface.co/willwade/mms-tts-multilingual-models-onnx/resolve/4f49fc254f11ddb0e35fbf25b6e48b04463a6779/urd-script_arabic/";

    /// <summary>One woman's voice, 16 kHz; a word takes a fraction of a second on a laptop CPU.</summary>
    public static readonly VoiceModel Urdu = new(
        "mms-tts-urd", "Urdu voice (Meta MMS)", "mms-tts-urd",
        [
            new(ModelFile, MmsUrdu + ModelFile, 114_032_388),
            new(TokensFile, MmsUrdu + TokensFile, 326),
        ]);
}

/// <summary>
/// Says Urdu words and sentences without the internet, for the Dictionary's speaker buttons (Windows has no
/// Urdu voice). The voice is downloaded on first use, loaded when needed and unloaded after a few idle minutes.
/// </summary>
public sealed class UrduVoiceService(ModelStore models, UrduSynthesizerFactory createSynthesizer)
{
    private static readonly TimeSpan KeepAlive = TimeSpan.FromMinutes(3);
    private const int MaxRemembered = 200;

    private readonly SemaphoreSlim _lock = new(1, 1);
    private IUrduSynthesizer? _synthesizer;
    private CancellationTokenSource? _unload;
    private readonly Dictionary<string, byte[]> _remembered = [];

    public VoiceModel Model => VoiceModel.Urdu;

    public bool IsDownloaded => models.IsDownloaded(Model);

    public Task DownloadAsync(IProgress<double>? progress, CancellationToken cancellationToken) =>
        models.DownloadAsync(Model, progress, cancellationToken);

    /// <summary>The text spoken, as a WAV file (16-bit, mono); empty when nothing in it can be said.</summary>
    public Task<byte[]> SayAsync(string text, CancellationToken cancellationToken) =>
        Task.Run(async () =>
        {
            text = text.Trim();
            await _lock.WaitAsync(cancellationToken);
            try
            {
                _unload?.Cancel();
                if (_remembered.TryGetValue(text, out var wav)) return wav;
                _synthesizer ??= createSynthesizer(models.GetDirectory(Model), Math.Max(1, Environment.ProcessorCount / 2));
                float[] samples = _synthesizer.Synthesize(text, cancellationToken);
                wav = samples.Length == 0 ? [] : Wav(samples, _synthesizer.SampleRate);
                if (_remembered.Count >= MaxRemembered) _remembered.Clear();
                _remembered[text] = wav;
                return wav;
            }
            finally
            {
                ScheduleUnload();
                _lock.Release();
            }
        }, cancellationToken);

    /// <summary>A WAV file of the samples: 16-bit PCM, one channel.</summary>
    public static byte[] Wav(float[] samples, int sampleRate)
    {
        using var stream = new MemoryStream(44 + samples.Length * 2);
        using (var w = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: true))
        {
            w.Write("RIFF"u8);
            w.Write(36 + samples.Length * 2);
            w.Write("WAVEfmt "u8);
            w.Write(16);
            w.Write((short)1);            // PCM
            w.Write((short)1);            // mono
            w.Write(sampleRate);
            w.Write(sampleRate * 2);      // bytes per second
            w.Write((short)2);            // bytes per sample
            w.Write((short)16);
            w.Write("data"u8);
            w.Write(samples.Length * 2);
            foreach (float s in samples) w.Write((short)Math.Round(Math.Clamp(s, -1f, 1f) * short.MaxValue));
        }
        return stream.ToArray();
    }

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
                _synthesizer?.Dispose();
                _synthesizer = null;
            }
            finally
            {
                _lock.Release();
            }
        }, TaskScheduler.Default);
    }
}
