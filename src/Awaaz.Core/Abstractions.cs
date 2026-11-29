namespace Awaaz.Core;

/// <summary>Microphone capture. Implementations deliver 16 kHz mono samples in the range -1..1.</summary>
public interface IAudioRecorder : IDisposable
{
    public const int SampleRate = 16000;

    event EventHandler<float[]>? SamplesAvailable;

    bool IsRecording { get; }

    /// <summary>
    /// Opens the microphone ahead of time without delivering audio. Many microphones produce a loud
    /// burst for about 1.5 s after opening, which would otherwise swallow the user's first words.
    /// </summary>
    void Prepare();

    /// <summary>Closes a microphone opened by <see cref="Prepare"/> while not recording.</summary>
    void Release();

    /// <summary>Starts delivering audio, beginning with a short pre-roll if the microphone was prepared.</summary>
    void Start();

    void Stop();
}

/// <summary>Offline speech-to-text engine.</summary>
public interface ISpeechRecognizer : IAsyncDisposable
{
    bool IsLoaded { get; }

    /// <summary>Which backend is running (e.g. "Vulkan", "Cpu"), for display.</summary>
    string? Backend { get; }

    Task LoadAsync(string modelPath, CancellationToken cancellationToken = default);

    /// <summary>Transcribes 16 kHz mono samples and yields the text segments as they are decoded.</summary>
    IAsyncEnumerable<string> TranscribeAsync(float[] samples, string languageCode, CancellationToken cancellationToken = default);
}
