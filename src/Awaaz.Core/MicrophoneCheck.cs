namespace Awaaz.Core;

/// <summary>What the open microphone has sent over the last few seconds.</summary>
public enum MicrophoneSound
{
    /// <summary>Not open, or not long enough to tell.</summary>
    Unknown,

    /// <summary>Sound all the time, as every working microphone gives (at least its own faint noise).</summary>
    Fine,

    /// <summary>
    /// Nothing at all: muted, switched off, turned all the way down, or noise cancelling that silences everything
    /// quieter than loud speech.
    /// </summary>
    Silent,

    /// <summary>
    /// Sound in bursts with total silence between: noise cancelling (a "noise gate") that cuts the quiet parts
    /// of speech, so words lose their beginnings and ends and cannot be recognized.
    /// </summary>
    CutsOut,

    /// <summary>
    /// Speech arrives without its high sounds (the "s", "sh", "ch", "t" of consonants): a microphone far from
    /// the mouth, covered or facing away, so similar words are mixed up ("چلو" heard as "چنو").
    /// </summary>
    Muffled,
}

/// <summary>
/// Tells a microphone that sends nothing, or cuts out, from one that works. Any working microphone hears at
/// least its own faint noise; stretches far quieter than that are silence made by the microphone itself.
/// Found with a headset whose noise cancelling sent total silence 92% of the time while the user spoke.
/// </summary>
public sealed class MicrophoneCheck
{
    private const int FrameSamples = IAudioRecorder.SampleRate / 50;   // 20 ms
    private const int WindowFrames = 3 * 50;                           // judged over the last 3 s
    private const float SilentRms = 0.0001f;                           // -80 dBFS: below any working microphone's noise
    private const double SilentShareForSilent = 0.95;
    private const double SilentShareForCutsOut = 0.25;

    // Brightness: the energy of the change from one sample to the next (a simple high-pass) over the energy
    // of the sound, in frames of speech. Clean read speech (FLEURS Urdu, 299 clips) had a median of 0.24 and
    // 0.064 or more in 99% of clips. A USB microphone whose speech had almost nothing above 1 kHz (most words
    // misheard by every model, even reading whole sessions as accurately as possible) gave 0.014-0.037,
    // usually under 0.03; Bluetooth earbuds (hands-free, 16 kHz) gave 0.034-0.046 with mostly right text. So
    // only clearly muffled sound is reported.
    private const double MuffledBrightness = 0.03;
    private const int BrightnessFrames = 4 * 50;     // the last 4 s of speech...
    private const int MinBrightnessFrames = 75;      // ...judged once there is 1.5 s of it
    private const float MinSpeechRms = 0.005f;       // -46 dBFS
    // Speech is what stands well above the background, taken as the quietest fifth of the last 3 s: a steady
    // hum or fan with nobody speaking (-37 dBFS) then counts as background, not as muffled speech.
    private const float SpeechOverNoise = 4;
    private const double BackgroundShare = 0.2;

    private readonly Queue<bool> _frames = new();
    private readonly Queue<float> _levels = new();
    private readonly float[] _sorted = new float[WindowFrames + 1];
    private readonly Queue<(double Energy, double Change)> _speech = new();
    private int _silentFrames;
    private double _sum, _changeSum, _speechEnergy, _speechChange;
    private float _previous;
    private int _frameFill;

    public MicrophoneSound Sound
    {
        get
        {
            lock (_frames)
            {
                if (_frames.Count < WindowFrames) return MicrophoneSound.Unknown;
                double share = _silentFrames / (double)_frames.Count;
                return share >= SilentShareForSilent ? MicrophoneSound.Silent
                    : share >= SilentShareForCutsOut ? MicrophoneSound.CutsOut
                    : _speech.Count >= MinBrightnessFrames && _speechChange / _speechEnergy < MuffledBrightness ? MicrophoneSound.Muffled
                    : MicrophoneSound.Fine;
            }
        }
    }

    public void Add(ReadOnlySpan<float> samples)
    {
        foreach (float sample in samples)
        {
            _sum += sample * sample;
            float change = sample - _previous;
            _changeSum += change * change;
            _previous = sample;
            if (++_frameFill < FrameSamples) continue;
            float rms = (float)Math.Sqrt(_sum / FrameSamples);
            bool silent = rms < SilentRms;
            lock (_frames)
            {
                _frames.Enqueue(silent);
                if (silent) _silentFrames++;
                if (_frames.Count > WindowFrames && _frames.Dequeue()) _silentFrames--;

                _levels.Enqueue(rms);
                if (_levels.Count > WindowFrames) _levels.Dequeue();
                _levels.CopyTo(_sorted, 0);
                Array.Sort(_sorted, 0, _levels.Count);
                float background = _sorted[(int)(_levels.Count * BackgroundShare)];
                bool speech = rms >= Math.Max(MinSpeechRms, background * SpeechOverNoise);
                if (speech)
                {
                    _speech.Enqueue((_sum, _changeSum));
                    _speechEnergy += _sum;
                    _speechChange += _changeSum;
                    if (_speech.Count > BrightnessFrames)
                    {
                        var (energy, old) = _speech.Dequeue();
                        _speechEnergy -= energy;
                        _speechChange -= old;
                    }
                }
            }
            _sum = 0;
            _changeSum = 0;
            _frameFill = 0;
        }
    }

    public void Reset()
    {
        lock (_frames)
        {
            _frames.Clear();
            _levels.Clear();
            _speech.Clear();
            _silentFrames = 0;
            _sum = _changeSum = _speechEnergy = _speechChange = 0;
            _previous = 0;
            _frameFill = 0;
        }
    }

    /// <summary>
    /// How bright the speech in a recording is (its last 4 s of speech; see <see cref="MuffledBrightness"/>),
    /// or null without speech.
    /// </summary>
    public static double? Brightness(ReadOnlySpan<float> samples)
    {
        var check = new MicrophoneCheck();
        check.Add(samples);
        lock (check._frames)
            return check._speech.Count == 0 ? null : check._speechChange / check._speechEnergy;
    }

    /// <summary>The share (0..1) of a recording in which the microphone sent total silence.</summary>
    public static double SilentShare(ReadOnlySpan<float> samples)
    {
        int frames = samples.Length / FrameSamples, silent = 0;
        for (int f = 0; f < frames; f++)
        {
            double sum = 0;
            foreach (float sample in samples.Slice(f * FrameSamples, FrameSamples)) sum += sample * sample;
            if (Math.Sqrt(sum / FrameSamples) < SilentRms) silent++;
        }
        return frames == 0 ? 0 : silent / (double)frames;
    }
}
