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

    private readonly Queue<bool> _frames = new();
    private int _silentFrames;
    private double _sum;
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
                    : MicrophoneSound.Fine;
            }
        }
    }

    public void Add(ReadOnlySpan<float> samples)
    {
        foreach (float sample in samples)
        {
            _sum += sample * sample;
            if (++_frameFill < FrameSamples) continue;
            bool silent = Math.Sqrt(_sum / FrameSamples) < SilentRms;
            _sum = 0;
            _frameFill = 0;
            lock (_frames)
            {
                _frames.Enqueue(silent);
                if (silent) _silentFrames++;
                if (_frames.Count > WindowFrames && _frames.Dequeue()) _silentFrames--;
            }
        }
    }

    public void Reset()
    {
        lock (_frames)
        {
            _frames.Clear();
            _silentFrames = 0;
            _sum = 0;
            _frameFill = 0;
        }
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
