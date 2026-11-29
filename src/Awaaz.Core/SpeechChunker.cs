namespace Awaaz.Core;

/// <summary>
/// Cuts a live microphone stream into utterances at natural pauses, so each sentence can be
/// transcribed while the user keeps talking. Uses a simple energy-based voice activity check
/// with an adaptive noise floor.
/// </summary>
public sealed class SpeechChunker
{
    private const int FrameSize = IAudioRecorder.SampleRate * 30 / 1000;          // 30 ms
    private const int PauseFrames = 700 / 30;                                      // 0.7 s of silence ends an utterance
    private const int ShortPauseFrames = 240 / 30;                                 // in a long utterance, a breath is enough
    private const int MinSpeechFrames = 450 / 30;                                  // ignore clicks and coughs shorter than 0.45 s
    private const int LongChunkSamples = IAudioRecorder.SampleRate * 10;           // after 10 s, cut at the next short pause...
    private const int MaxChunkSamples = IAudioRecorder.SampleRate * 20;            // ...and never let one utterance pass 20 s
    private const int LeadInSamples = IAudioRecorder.SampleRate * 600 / 1000;      // keep 0.6 s before speech starts (soft first syllables)
    private const float MinThreshold = 0.006f;
    private const float MaxThreshold = 0.02f;

    // Many microphones open with a loud burst that fades out over about 1.5 s (measured: full-scale for
    // ~1 s, then decaying). It is dropped until the level has settled, so it is not taken for speech.
    private const float WarmUpSettledRms = 0.1f;
    private const int WarmUpSettledFrames = 3;
    private const int MaxWarmUpFrames = 2000 / 30;

    private readonly List<float> _chunk = [];
    private readonly List<float> _frame = new(FrameSize);
    private float _noiseFloor = 0.003f;
    private int _speechFrames;
    private int _silentFrames;
    private bool _warmingUp = true;
    private int _warmUpFrames;
    private int _settledFrames;

    /// <summary>Raised with each finished utterance.</summary>
    public event EventHandler<float[]>? ChunkReady;

    /// <summary>Latest input loudness (0..1), for a level meter.</summary>
    public float Level { get; private set; }

    public void Add(ReadOnlySpan<float> samples)
    {
        foreach (float sample in samples)
        {
            _frame.Add(sample);
            if (_frame.Count == FrameSize)
            {
                ProcessFrame();
                _frame.Clear();
            }
        }
    }

    /// <summary>The utterance spoken so far (not yet ended by a pause), or null if there is no speech yet.</summary>
    public float[]? SnapshotCurrent() => _speechFrames > 0 ? _chunk.ToArray() : null;

    /// <summary>Emits whatever speech is buffered (called when recording stops).</summary>
    public void Flush()
    {
        if (_frame.Count > 0)
        {
            _chunk.AddRange(_frame);
            _frame.Clear();
        }
        Emit();
    }

    private void ProcessFrame()
    {
        double sum = 0;
        foreach (float s in _frame) sum += s * s;
        float rms = (float)Math.Sqrt(sum / _frame.Count);
        Level = Math.Min(1f, rms * 8);

        if (_warmingUp)
        {
            _warmUpFrames++;
            _settledFrames = rms < WarmUpSettledRms ? _settledFrames + 1 : 0;
            if (_settledFrames < WarmUpSettledFrames && _warmUpFrames < MaxWarmUpFrames) return;
            _warmingUp = false;
        }

        float threshold = Math.Clamp(_noiseFloor * 3, MinThreshold, MaxThreshold);
        bool isSpeech = rms > threshold;

        // Track background noise: follow it down quickly, up only slowly and only from clearly quiet
        // frames, so soft speech does not slowly raise the bar and get treated as silence.
        if (rms < _noiseFloor)
            _noiseFloor = _noiseFloor * 0.8f + rms * 0.2f;
        else if (rms < threshold * 0.5f)
            _noiseFloor = _noiseFloor * 0.98f + rms * 0.02f;

        _chunk.AddRange(_frame);

        if (isSpeech)
        {
            _speechFrames++;
            _silentFrames = 0;
        }
        else if (_speechFrames > 0)
        {
            _silentFrames++;
        }
        else if (_chunk.Count > LeadInSamples)
        {
            // Still waiting for speech: keep only a short lead-in.
            _chunk.RemoveRange(0, _chunk.Count - LeadInSamples);
        }

        bool pause = _speechFrames > 0 && _silentFrames >= PauseFrames;
        bool breathInLongUtterance = _chunk.Count >= LongChunkSamples && _silentFrames >= ShortPauseFrames;
        if (pause || breathInLongUtterance || _chunk.Count >= MaxChunkSamples)
            Emit();
    }

    private void Emit()
    {
        if (_speechFrames >= MinSpeechFrames)
            ChunkReady?.Invoke(this, _chunk.ToArray());

        // Tried: starting the next utterance with this one's trailing silence, to stop the first word of
        // the next clip being dropped. It did not bring the word back and added stray syllables, so the
        // next utterance starts fresh; "more accurate" re-reads utterances together instead.
        _chunk.Clear();
        _speechFrames = 0;
        _silentFrames = 0;
    }
}
