#if DEBUG
using System.IO;
using Awaaz.Core;
using NAudio.Wave;

namespace Awaaz.Desktop;

/// <summary>
/// Test stand-in for the microphone (debug builds only): when AWAAZ_TEST_AUDIO names a 16 kHz mono WAV
/// file, pressing the mic button plays that file into the app at real-time speed, then silence.
/// Lets the whole app be tested end to end with a known recording.
/// </summary>
public sealed class FileAudioRecorder(string path) : IAudioRecorder
{
    private const int BlockSamples = IAudioRecorder.SampleRate / 10;   // 100 ms, like the microphone

    private CancellationTokenSource? _playing;
    private Task? _player;

    public event EventHandler<float[]>? SamplesAvailable;

    public bool IsRecording => _playing is not null;

    public void Prepare() { }

    public void Release() { }

    public IReadOnlyList<Microphone> GetMicrophones() => [new($"Test audio: {Path.GetFileName(path)}", IsDefault: true)];

    public string? Microphone { get; set; }

    public bool IsOpen => IsRecording;

    public float Level => 0;

    // Judged on the file's own sound only, not on the silence played after it ends.
    private readonly MicrophoneCheck _check = new();

    public MicrophoneSound Sound => _check.Sound;

    public string? OpenMicrophone => IsRecording ? GetMicrophones()[0].Name : null;

    public void Start()
    {
        var samples = Read(path);
        _playing = new CancellationTokenSource();
        var token = _playing.Token;
        _player = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(100));
            for (int at = 0; !token.IsCancellationRequested; at += BlockSamples)
            {
                var block = new float[BlockSamples];
                if (at < samples.Length)
                {
                    Array.Copy(samples, at, block, 0, Math.Min(BlockSamples, samples.Length - at));
                    _check.Add(block);
                }
                SamplesAvailable?.Invoke(this, block);
                try { await timer.WaitForNextTickAsync(token); } catch (OperationCanceledException) { }
            }
        });
    }

    public void Stop()
    {
        _playing?.Cancel();
        _player?.Wait();
        _playing = null;
    }

    public void Dispose() => Stop();

    private static float[] Read(string file)
    {
        using var reader = new WaveFileReader(file);
        var bytes = new byte[reader.Length];
        int n = reader.Read(bytes, 0, bytes.Length);
        var samples = new float[n / 2];
        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
        return samples;
    }
}
#endif
