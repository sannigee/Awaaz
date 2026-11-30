using Awaaz.Core;
using NAudio.Wave;

namespace Awaaz.Desktop;

/// <summary>
/// Windows microphone capture via NAudio, converted to 16 kHz mono float samples. The device can be
/// opened early (<see cref="Prepare"/>) so its start-up burst is over before the user speaks; audio is
/// only delivered between <see cref="Start"/> and <see cref="Stop"/>.
/// </summary>
public sealed class NAudioRecorder : IAudioRecorder
{
    private const int BufferMilliseconds = 100;
    private const int PreRollSamples = IAudioRecorder.SampleRate / 2; // 0.5 s before the button press

    private readonly Lock _lock = new();
    private readonly Queue<float[]> _preRoll = new();
    private int _preRollSamples;
    private WaveInEvent? _waveIn;
    private bool _delivering;
    private bool _stayOpen;
    private int _buffersUntilStop = -1;
    private ManualResetEventSlim? _tailDelivered;
    private string? _microphone;
    private bool _switchAfterRecording;
    private volatile float _level;
    private readonly MicrophoneCheck _check = new();
    private volatile string? _openName;

    public event EventHandler<float[]>? SamplesAvailable;

    public bool IsRecording => _delivering;

    public bool IsOpen => _waveIn is not null;

    public float Level => _waveIn is null ? 0 : _level;

    public MicrophoneSound Sound => _waveIn is null ? MicrophoneSound.Unknown : _check.Sound;

    public string? OpenMicrophone => _waveIn is null ? null : _openName;

    public IReadOnlyList<Microphone> GetMicrophones() =>
        [.. WindowsMicrophones.List().Select(d => new Microphone(d.Name, d.IsDefault))];

    public string? Microphone
    {
        get => _microphone;
        set
        {
            if (value == _microphone) return;
            _microphone = value;
            if (_waveIn is null) return;
            // A recording keeps its microphone to the end.
            if (_delivering) _switchAfterRecording = true;
            else Reopen();
        }
    }

    private void Reopen()
    {
        _switchAfterRecording = false;
        Close();
        Open();
    }

    public void Prepare()
    {
        _stayOpen = true;
        Open();
    }

    public void Release()
    {
        _stayOpen = false;
        if (!_delivering) Close();
    }

    public void Start()
    {
        Open();
        float[][] preRoll;
        lock (_lock)
        {
            preRoll = [.. _preRoll];
            _preRoll.Clear();
            _preRollSamples = 0;
            _delivering = true;
        }
        foreach (var block in preRoll)
            SamplesAvailable?.Invoke(this, block);
    }

    public void Stop()
    {
        if (!_delivering) return;

        // The end of what was just said is still in the driver's buffers; let two more arrive.
        using (var tail = new ManualResetEventSlim())
        {
            lock (_lock)
            {
                _tailDelivered = tail;
                _buffersUntilStop = 2;
            }
            tail.Wait(TimeSpan.FromMilliseconds(BufferMilliseconds * 4));
            lock (_lock)
            {
                _delivering = false;
                _tailDelivered = null;
                _buffersUntilStop = -1;
            }
        }

        if (!_stayOpen) Close();
        else if (_switchAfterRecording) Reopen();
    }

    private void Open()
    {
        if (_waveIn is not null) return;

        // WaveInEvent raises its events on the SynchronizationContext it was created on; creating it
        // without one keeps them off the UI thread.
        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(null);
        WaveInEvent waveIn;
        try
        {
            // Windows resamples the microphone to the format we ask for.
            waveIn = new WaveInEvent
            {
                DeviceNumber = ChooseDevice(),
                WaveFormat = new WaveFormat(IAudioRecorder.SampleRate, 16, 1),
                BufferMilliseconds = BufferMilliseconds,
            };
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }

        waveIn.DataAvailable += OnData;
        try
        {
            waveIn.StartRecording();
        }
        catch
        {
            waveIn.DataAvailable -= OnData;
            waveIn.Dispose();
            throw;
        }
        _waveIn = waveIn;
    }

    // The chosen microphone if it is connected, otherwise the one Windows uses by default.
    private int ChooseDevice()
    {
        _switchAfterRecording = false;
        _check.Reset();
        var devices = WindowsMicrophones.List();
        var device = devices.FirstOrDefault(d => _microphone is not null && d.Name == _microphone)
                     ?? devices.FirstOrDefault(d => d.IsDefault);
        _openName = device?.Name;
        return device?.Number ?? WindowsMicrophones.DefaultNumber;
    }

    private void Close()
    {
        var waveIn = _waveIn;
        if (waveIn is null) return;
        _waveIn = null;
        _level = 0;
        waveIn.DataAvailable -= OnData;
        waveIn.StopRecording();
        waveIn.Dispose();
        lock (_lock)
        {
            _preRoll.Clear();
            _preRollSamples = 0;
        }
    }

    private void OnData(object? sender, WaveInEventArgs e)
    {
        var samples = new float[e.BytesRecorded / 2];
        double sumOfSquares = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            samples[i] = BitConverter.ToInt16(e.Buffer, i * 2) / 32768f;
            sumOfSquares += samples[i] * samples[i];
        }
        // Scaled like the dictation level meter (SpeechChunker), so both read the same.
        if (samples.Length > 0) _level = (float)Math.Min(1.0, Math.Sqrt(sumOfSquares / samples.Length) * 8);
        _check.Add(samples);

        bool deliver;
        lock (_lock)
        {
            deliver = _delivering;
            if (!deliver)
            {
                // Not recording: keep only the last half second as pre-roll.
                _preRoll.Enqueue(samples);
                _preRollSamples += samples.Length;
                while (_preRollSamples - _preRoll.Peek().Length >= PreRollSamples)
                    _preRollSamples -= _preRoll.Dequeue().Length;
            }
        }

        if (!deliver) return;
        SamplesAvailable?.Invoke(this, samples);

        lock (_lock)
        {
            if (_buffersUntilStop > 0 && --_buffersUntilStop == 0)
                _tailDelivered?.Set();
        }
    }

    public void Dispose()
    {
        _stayOpen = false;
        _delivering = false;
        Close();
    }
}
