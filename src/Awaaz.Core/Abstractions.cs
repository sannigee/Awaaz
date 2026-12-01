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

    /// <summary>The microphones on this device, for the user to choose from.</summary>
    IReadOnlyList<Microphone> GetMicrophones();

    /// <summary>
    /// The name of the microphone to record from; null follows the device's default microphone, as does a
    /// microphone that is not connected. An open microphone switches over at once.
    /// </summary>
    string? Microphone { get; set; }

    /// <summary>Whether the microphone is open now, either prepared or recording.</summary>
    bool IsOpen { get; }

    /// <summary>
    /// How loud the latest sound from the open microphone was, from 0 to 1. Also measured while not
    /// recording, so the user can check which microphone hears them.
    /// </summary>
    float Level { get; }

    /// <summary>Whether the open microphone sends sound, nothing, or cuts out (see <see cref="MicrophoneCheck"/>).</summary>
    MicrophoneSound Sound { get; }

    /// <summary>The name of the microphone open now, or null when none is.</summary>
    string? OpenMicrophone { get; }
}

/// <summary>A microphone the user can choose; <paramref name="IsDefault"/> marks the one the device uses by default.</summary>
public sealed record Microphone(string Name, bool IsDefault);

/// <summary>Offline speech-to-text engine.</summary>
public interface ISpeechRecognizer : IAsyncDisposable
{
    bool IsLoaded { get; }

    /// <summary>Which backend is running (e.g. "Vulkan", "Cpu"), for display.</summary>
    string? Backend { get; }

    Task LoadAsync(string modelPath, CancellationToken cancellationToken = default);

    /// <summary>Transcribes 16 kHz mono samples and yields the text segments as they are decoded.</summary>
    IAsyncEnumerable<string> TranscribeAsync(float[] samples, string languageCode, CancellationToken cancellationToken = default);

    /// <summary>
    /// Transcribes a passage read again to correct it (sentences joined together), more carefully than live
    /// text: slower, but without stopping early and dropping the rest of the passage. With
    /// <paramref name="mostAccurate"/> it takes the most time and makes the fewest mistakes.
    /// </summary>
    IAsyncEnumerable<string> TranscribePassageAsync(
        float[] samples, string languageCode, bool mostAccurate, CancellationToken cancellationToken = default) =>
        TranscribeAsync(samples, languageCode, cancellationToken);
}
