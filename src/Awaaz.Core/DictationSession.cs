using System.Threading.Channels;

namespace Awaaz.Core;

public enum DictationState
{
    Idle,
    Listening,
    Finishing,
}

/// <summary>Text for one utterance (the speech between two pauses).</summary>
public sealed record UtteranceText(int Id, string Text)
{
    /// <summary>The utterance's audio (final text only), so it can be read again by a more accurate model.</summary>
    public float[]? Samples { get; init; }

    public string Language { get; init; } = SpeechLanguage.Urdu.Code;
}

/// <summary>
/// Microphone -> pause detection -> speech recognizer pipeline, in two passes:
/// <list type="bullet">
/// <item>An optional small, fast <i>draft</i> model keeps re-reading the sentence being spoken, so text
/// appears while the user talks (<see cref="DraftUpdated"/>).</item>
/// <item>When the user pauses, the accurate <i>final</i> model transcribes the whole utterance in the
/// background and its text replaces the draft (<see cref="FinalRecognized"/>).</item>
/// </list>
/// </summary>
/// <param name="draftLanguage">If set, the draft model only works for this language (e.g. an Urdu-only model).</param>
/// <param name="draftOnlyWhenIdle">
/// True when both models share the same hardware: the draft then only runs while the final model has
/// nothing to do, so the accurate text is never delayed by the preview.
/// </param>
public sealed class DictationSession(
    IAudioRecorder recorder, ISpeechRecognizer finalRecognizer, ISpeechRecognizer? draftRecognizer, bool draftOnlyWhenIdle = false,
    DiagnosticLog? diagnostics = null, string? draftLanguage = null, Func<string, string, string>? fixText = null)
{
    private static readonly TimeSpan DraftPollInterval = TimeSpan.FromMilliseconds(250);
    private const int DraftMinNewSamples = IAudioRecorder.SampleRate * 3 / 4;   // re-draft after 0.75 s of new speech
    private const int DraftMinSamples = IAudioRecorder.SampleRate * 3 / 2;      // shorter clips mostly give junk

    private readonly Lock _lock = new();
    private readonly HashSet<int> _finalized = [];
    private SpeechChunker? _chunker;
    private Channel<(int Id, float[] Samples, long Queued)>? _queue;
    private Task? _finalWorker;
    private Task? _draftWorker;
    private CancellationTokenSource? _cancel;
    private CancellationTokenSource? _draftCancel;
    private (int Id, float[] Samples)? _endedNeedingDraft;
    private int _nextId;
    private int _lastDraftLength;
    private int _pending;
    private string _language = SpeechLanguage.Urdu.Code;

    public DictationState State { get; private set; } = DictationState.Idle;

    /// <summary>Whether a live draft is written for the current (or next) session's language.</summary>
    public bool HasDraftModel => draftRecognizer is not null && (draftLanguage is null || draftLanguage == _language);

    /// <summary>Utterances recorded but not yet finally transcribed.</summary>
    public int PendingChunks => Volatile.Read(ref _pending);

    public float Level => _chunker?.Level ?? 0;

    /// <summary>A quick, possibly wrong, preview of an utterance. Later drafts for the same id replace earlier ones.</summary>
    public event EventHandler<UtteranceText>? DraftUpdated;

    /// <summary>The accurate text of an utterance; replaces its draft. Raised in utterance order.</summary>
    public event EventHandler<UtteranceText>? FinalRecognized;

    public event EventHandler<Exception>? Failed;

    /// <summary>Raised whenever state or the queue changes.</summary>
    public event EventHandler? Changed;

    public void Start(string languageCode)
    {
        if (State != DictationState.Idle) return;

        _language = languageCode;
        diagnostics?.StartSession(languageCode);
        _cancel = new CancellationTokenSource();
        _draftCancel = CancellationTokenSource.CreateLinkedTokenSource(_cancel.Token);
        _queue = Channel.CreateUnbounded<(int, float[], long)>(new UnboundedChannelOptions { SingleReader = true });
        _finalized.Clear();
        _endedNeedingDraft = null;
        _lastDraftLength = 0;
        _chunker = new SpeechChunker();
        _chunker.ChunkReady += OnChunkReady;

        _finalWorker = Task.Run(() => FinalLoopAsync(_queue.Reader, _cancel.Token));
        bool draftFits = draftRecognizer is not null && (draftLanguage is null || draftLanguage == languageCode);
        _draftWorker = draftFits ? Task.Run(() => DraftLoopAsync(_draftCancel.Token)) : null;

        recorder.SamplesAvailable += OnSamples;
        recorder.Start();
        diagnostics?.Microphone(recorder.OpenMicrophone);
        SetState(DictationState.Listening);
    }

    /// <summary>Stops the microphone and waits until everything already spoken is transcribed.</summary>
    public async Task StopAsync()
    {
        if (State != DictationState.Listening) return;

        recorder.Stop();
        recorder.SamplesAvailable -= OnSamples;
        lock (_lock) _chunker?.Flush();
        diagnostics?.EndSession();
        _queue?.Writer.TryComplete();
        SetState(DictationState.Finishing);

        if (_finalWorker is not null) await _finalWorker;
        await StopDraftWorkerAsync();
        SetState(DictationState.Idle);
    }

    /// <summary>Stops immediately and drops anything not yet transcribed.</summary>
    public async Task CancelAsync()
    {
        if (State == DictationState.Idle) return;

        recorder.Stop();
        recorder.SamplesAvailable -= OnSamples;
        diagnostics?.EndSession();
        _queue?.Writer.TryComplete();
        _cancel?.Cancel();

        try
        {
            if (_finalWorker is not null) await _finalWorker;
        }
        catch (OperationCanceledException)
        {
        }
        await StopDraftWorkerAsync();

        Interlocked.Exchange(ref _pending, 0);
        SetState(DictationState.Idle);
    }

    private void OnSamples(object? sender, float[] samples)
    {
        diagnostics?.AddMicrophoneAudio(samples);
        lock (_lock) _chunker?.Add(samples);
    }

    // Called under _lock (from Add or Flush).
    private void OnChunkReady(object? sender, float[] chunk)
    {
        int id = _nextId++;
        // Re-draft the finished utterance only if the last live draft missed a noticeable part of it.
        if (_draftWorker is not null && chunk.Length - _lastDraftLength >= DraftMinNewSamples) _endedNeedingDraft = (id, chunk);
        _lastDraftLength = 0;
        Interlocked.Increment(ref _pending);
        _queue!.Writer.TryWrite((id, chunk, System.Diagnostics.Stopwatch.GetTimestamp()));
        OnChanged();
    }

    private async Task FinalLoopAsync(ChannelReader<(int Id, float[] Samples, long Queued)> reader, CancellationToken cancellationToken)
    {
        await foreach (var (id, samples, queued) in reader.ReadAllAsync(cancellationToken))
        {
            try
            {
                var waited = DiagnosticLog.Since(queued);
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                string text = await TranscribeAllAsync(finalRecognizer, samples, cancellationToken);
                diagnostics?.Utterance(id, samples, text, DiagnosticLog.Since(started), waited);
                lock (_lock) _finalized.Add(id);
                FinalRecognized?.Invoke(this, new UtteranceText(id, Fix(text)) { Samples = samples, Language = _language });
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                lock (_lock) _finalized.Add(id);
                FinalRecognized?.Invoke(this, new UtteranceText(id, string.Empty));
                Failed?.Invoke(this, ex);
            }
            finally
            {
                Interlocked.Decrement(ref _pending);
                OnChanged();
            }
        }
    }

    private async Task DraftLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var job = TakeDraftJob();
                if (job is null)
                {
                    await Task.Delay(DraftPollInterval, cancellationToken);
                    continue;
                }

                string text = await TranscribeAllAsync(draftRecognizer!, job.Value.Samples, cancellationToken);
                bool stale;
                lock (_lock) stale = _finalized.Contains(job.Value.Id);
                if (!stale && text.Length > 0)
                    DraftUpdated?.Invoke(this, new UtteranceText(job.Value.Id, Fix(text)));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            // The draft is only a preview; losing it must not stop dictation.
            Failed?.Invoke(this, ex);
        }
    }

    /// <summary>
    /// Picks what the draft model should read next: a just-finished utterance (so its preview is
    /// complete while the final model works), otherwise the sentence currently being spoken once it
    /// has grown enough.
    /// </summary>
    private (int Id, float[] Samples)? TakeDraftJob()
    {
        lock (_lock)
        {
            if (draftOnlyWhenIdle && PendingChunks > 0) return null;

            if (_endedNeedingDraft is { } ended)
            {
                _endedNeedingDraft = null;
                if (!_finalized.Contains(ended.Id)) return ended;
            }

            if (State != DictationState.Listening || _chunker is null) return null;
            var current = _chunker.SnapshotCurrent();
            if (current is null || current.Length < DraftMinSamples || current.Length - _lastDraftLength < DraftMinNewSamples)
                return null;

            _lastDraftLength = current.Length;
            return (_nextId, current);
        }
    }

    private async Task<string> TranscribeAllAsync(ISpeechRecognizer recognizer, float[] samples, CancellationToken cancellationToken)
    {
        var text = new System.Text.StringBuilder();
        await foreach (string segment in recognizer.TranscribeAsync(samples, _language, cancellationToken))
            text.Append(segment).Append(' ');
        return TextCleanup.Clean(text.ToString()).Trim();
    }

    // The user's own corrections ("My words"); diagnostics keep what the model actually wrote.
    private string Fix(string text) => fixText is null ? text : fixText(text, _language);

    private async Task StopDraftWorkerAsync()
    {
        _draftCancel?.Cancel();
        if (_draftWorker is not null) await _draftWorker;
    }

    private void SetState(DictationState state)
    {
        State = state;
        OnChanged();
    }

    private void OnChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
