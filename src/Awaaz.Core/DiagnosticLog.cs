using System.Diagnostics;
using System.Text;

namespace Awaaz.Core;

/// <summary>
/// Keeps each utterance's audio (WAV) with its text and timing, so problems seen with a real
/// microphone can be replayed and measured. Stays on this computer.
/// </summary>
public sealed class DiagnosticLog(string directory)
{
    private readonly Lock _lock = new();
    private readonly List<float> _sessionAudio = [];
    private string? _sessionDir;

    /// <summary>Written at the top of each session log, e.g. the model in use.</summary>
    public string Description { get; set; } = string.Empty;

    public void StartSession(string language)
    {
        _sessionDir = Path.Combine(directory, DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss"));
        Directory.CreateDirectory(_sessionDir);
        lock (_lock) _sessionAudio.Clear();
        Append($"{Description} language={language}");
    }

    /// <summary>Which microphone the session records from.</summary>
    public void Microphone(string? name)
    {
        if (_sessionDir is not null) Append($"microphone={name ?? "(unknown)"}");
    }

    /// <summary>Everything the microphone delivered, so it can be compared with the text written.</summary>
    public void AddMicrophoneAudio(float[] samples)
    {
        lock (_lock) _sessionAudio.AddRange(samples);
    }

    public void EndSession()
    {
        if (_sessionDir is null) return;
        float[] audio;
        lock (_lock)
        {
            audio = _sessionAudio.ToArray();
            _sessionAudio.Clear();
        }
        WriteWav(Path.Combine(_sessionDir, "microphone.wav"), audio);
        // Total silence from the microphone itself (muted, or noise cancelling cutting speech) is the usual
        // reason for missing or garbled text, so it is noted.
        Append($"session ended, microphone audio={audio.Length / (double)IAudioRecorder.SampleRate:F1}s " +
               $"silent={MicrophoneCheck.SilentShare(audio) * 100:F0}% brightness={MicrophoneCheck.Brightness(audio)?.ToString("F3") ?? "-"}");
    }

    public void Utterance(int id, float[] samples, string text, TimeSpan transcribeTime, TimeSpan waitedInQueue)
    {
        if (_sessionDir is null) return;
        double seconds = samples.Length / (double)IAudioRecorder.SampleRate;
        WriteWav(Path.Combine(_sessionDir, $"utterance-{id:D3}.wav"), samples);
        Append($"#{id} audio={seconds:F1}s queued={waitedInQueue.TotalSeconds:F1}s transcribe={transcribeTime.TotalSeconds:F1}s " +
               $"speed={seconds / Math.Max(0.01, transcribeTime.TotalSeconds):F2}x text={text}");
    }

    /// <summary>A passage read again by "more accurate" or auto-correct, with this model (logged in the last session's folder).</summary>
    public void Improved(int index, int count, double audioSeconds, TimeSpan time, string text, string model)
    {
        if (_sessionDir is null) return;
        Append($"improve {index + 1}/{count} model={model} audio={audioSeconds:F1}s time={time.TotalSeconds:F1}s " +
               $"speed={audioSeconds / Math.Max(0.01, time.TotalSeconds):F2}x text={text}");
    }

    /// <summary>A free-form line in the last session's log (for example why reading online failed).</summary>
    public void Note(string line)
    {
        if (_sessionDir is null) return;
        Append(line);
    }

    private void Append(string line)
    {
        lock (_lock)
            File.AppendAllText(Path.Combine(_sessionDir!, "log.txt"), $"[{DateTime.Now:HH:mm:ss}] {line}{Environment.NewLine}", Encoding.UTF8);
    }

    private static void WriteWav(string path, float[] samples)
    {
        using var writer = new BinaryWriter(File.Create(path));
        int dataBytes = samples.Length * 2;
        writer.Write("RIFF"u8);
        writer.Write(36 + dataBytes);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);                                   // fmt chunk size
        writer.Write((short)1);                             // PCM
        writer.Write((short)1);                             // mono
        writer.Write(IAudioRecorder.SampleRate);
        writer.Write(IAudioRecorder.SampleRate * 2);        // byte rate
        writer.Write((short)2);                             // block align
        writer.Write((short)16);                            // bits per sample
        writer.Write("data"u8);
        writer.Write(dataBytes);
        foreach (float s in samples)
            writer.Write((short)Math.Clamp(s * 32767f, short.MinValue, short.MaxValue));
    }

    /// <summary>Time since a timestamp from <see cref="Stopwatch.GetTimestamp"/>.</summary>
    public static TimeSpan Since(long timestamp) => Stopwatch.GetElapsedTime(timestamp);
}
