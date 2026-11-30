namespace Awaaz.Core;

/// <summary>Things the UI needs from the host platform (desktop or mobile).</summary>
public interface IPlatformActions
{
    /// <summary>Lets the user pick where to save; returns the saved path, or null if cancelled.</summary>
    Task<string?> SaveTextFileAsync(string suggestedName, string text);

    /// <summary>Raised when the user presses the dictation shortcut anywhere in the system (any thread).</summary>
    event EventHandler? TypingHotkeyPressed;

    /// <summary>
    /// Sets the system-wide dictation shortcut (one of <see cref="AppSettings.TypingHotkeys"/>; empty turns it off).
    /// Returns false if the platform has no such feature or another app already uses the shortcut.
    /// </summary>
    bool SetTypingHotkey(string hotkey);

    /// <summary>
    /// Types text into the app that has the keyboard focus, as if typed on the keyboard. Returns false
    /// when that is Awaaz itself (its own text box already gets the text) or typing is not possible.
    /// </summary>
    Task<bool> TypeIntoActiveAppAsync(string text);

    /// <summary>Shows a small "listening" note on screen while dictating into another app; null hides it.</summary>
    void ShowTypingStatus(string? status);

    /// <summary>
    /// Switches the keyboard to Urdu while the cursor is in a field for Urdu text (true), and back to the
    /// keyboard used before when it leaves (false). Returns false when there is no Urdu keyboard on this
    /// device, so the app can show its own.
    /// </summary>
    bool UseUrduKeyboard(bool urdu);
}

/// <summary>
/// Creates a recognizer: (run this model on the GPU, GPU device, CPU threads, make the GPU available to
/// models loaded later in this process).
/// </summary>
public delegate ISpeechRecognizer RecognizerFactory(bool useGpu, int gpuDevice, int threads, bool gpuRuntime);

/// <summary>
/// Owns the selected models, the recognizers and the dictation session for the whole app, so every
/// screen shares one loaded model.
/// </summary>
public sealed class SpeechService(
    AppPaths paths, ModelStore models, IAudioRecorder recorder, RecognizerFactory createRecognizer, DeviceInfo device)
{
    /// <summary>Settings value meaning "pick the model that suits this computer and language".</summary>
    public const string AutoModelKey = "auto";

    /// <summary>
    /// The fast model that writes the live preview while the user is still talking: the Urdu-trained
    /// one when the selected model is Urdu-only and it is installed, otherwise the generic base model.
    /// </summary>
    public SpeechModel DraftModel =>
        SelectedModel.UrduOnly && models.IsDownloaded(SpeechModel.UrduFast) ? SpeechModel.UrduFast : SpeechModel.Base;

    private readonly DiagnosticLog _diagnostics = new(paths.Diagnostics);
    private ISpeechRecognizer? _final;
    private ISpeechRecognizer? _draft;
    private string? _loadedKey;

    public AppSettings Settings { get; } = AppSettings.Load(paths.Settings);

    public ModelStore Models => models;

    public bool IsAutomatic => Settings.ModelKey == AutoModelKey;

    public SpeechModel SelectedModel => IsAutomatic ? RecommendedModel : SpeechModel.FromKey(Settings.ModelKey);

    /// <summary>
    /// The light model on ordinary computers (runs on the CPU, faster than speech, about 300 MB of RAM);
    /// the accurate one only with a strong graphics card. Urdu-trained models for Urdu, generic ones otherwise.
    /// </summary>
    public SpeechModel RecommendedModel
    {
        get
        {
            bool urdu = Settings.LanguageCode == SpeechLanguage.Urdu.Code;
            SpeechModel[] preference = (urdu, device.IsStrong) switch
            {
                (true, true) => [SpeechModel.UrduAccurate, SpeechModel.UrduFast, SpeechModel.Turbo],
                (true, false) => [SpeechModel.UrduFast, SpeechModel.Base],
                (false, true) => [SpeechModel.Turbo, SpeechModel.Base],
                (false, false) => [SpeechModel.Base],
            };
            // A model already on this computer comes first, so a strong computer is not held up by a large
            // download; Urdu accurate gets downloaded when the user first asks for "Further accurate".
            return preference.FirstOrDefault(models.IsDownloaded)
                ?? preference.FirstOrDefault(m => m.CanDownload) ?? SpeechModel.Base;
        }
    }

    public DeviceInfo Device => device;

    public SpeechLanguage SelectedLanguage => SpeechLanguage.FromCode(Settings.LanguageCode);

    public DictationSession? Session { get; private set; }

    public string? Backend => _final?.Backend;

    public bool IsReady => Session is not null && _loadedKey == LoadKey;

    /// <summary>GPU settings take effect after a restart because the native runtime is loaded once per process.</summary>
    public bool RestartRequired { get; private set; }

    /// <summary>Why the live preview is unavailable, if it is enabled but could not be prepared.</summary>
    public string? DraftProblem { get; private set; }

    // A model that keeps up with speech writes the real text live, so a rough draft would only add noise.
    private bool UseDraft => Settings.LiveDraft && !SelectedModel.KeepsUp;

    // Models that keep up with speech run on the CPU: that works on any computer, needs no graphics
    // driver, and in testing Urdu fast was already 2x faster than speech there.
    private bool UseGpu => GpuEnabled && !SelectedModel.KeepsUp;

    // The graphics card is used when allowed and when it is faster than the processor (see DeviceInfo.GpuHelps).
    private bool GpuEnabled => Settings.UseGpu && device.GpuHelps;

    private string LoadKey => $"{SelectedModel.Key}|{UseDraft}|{DraftModel.Key}";

    public void SaveSettings() => Settings.Save(paths.Settings);

    /// <summary>Opens or closes the microphone ahead of recording, following the setting.</summary>
    public void ApplyMicrophoneSetting()
    {
        recorder.Microphone = Settings.Microphone;
        if (Settings.KeepMicrophoneReady) recorder.Prepare();
        else recorder.Release();
    }

    public void SetKeepMicrophoneReady(bool keepReady)
    {
        Settings.KeepMicrophoneReady = keepReady;
        SaveSettings();
        ApplyMicrophoneSetting();
    }

    /// <summary>The microphones on this computer, for the user to choose from.</summary>
    public IReadOnlyList<Microphone> GetMicrophones() => recorder.GetMicrophones();

    public bool IsMicrophoneOpen => recorder.IsOpen;

    /// <summary>How loud the open microphone hears it now, from 0 to 1, also while not recording.</summary>
    public float MicrophoneLevel => recorder.Level;

    /// <summary>Whether the open microphone sends sound, nothing at all, or cuts out between sounds.</summary>
    public MicrophoneSound MicrophoneSound => recorder.Sound;

    /// <summary>Records from the named microphone from now on (null: the Windows default) and remembers it.</summary>
    public void SetMicrophone(string? name)
    {
        Settings.Microphone = name;
        SaveSettings();
        recorder.Microphone = name;
    }

    public void SetGpu(bool useGpu)
    {
        if (Settings.UseGpu == useGpu) return;
        Settings.UseGpu = useGpu;
        SaveSettings();
        RestartRequired = _final is not null;
    }

    /// <summary>Loads the selected model (if downloaded) and the draft model, replacing previously loaded ones.</summary>
    public async Task LoadSelectedModelAsync(CancellationToken cancellationToken = default)
    {
        if (_loadedKey == LoadKey || !models.IsDownloaded(SelectedModel)) return;

        if (Session is not null) await Session.CancelAsync();
        if (_final is not null) await _final.DisposeAsync();
        if (_draft is not null) await _draft.DisposeAsync();
        _final = _draft = null;
        DraftProblem = null;

        // Leave a couple of cores for the draft model so the preview keeps up.
        int cores = Math.Max(1, Environment.ProcessorCount / 2);
        _final = createRecognizer(UseGpu, Settings.GpuDevice, UseDraft ? Math.Max(1, cores - 1) : cores, GpuEnabled);
        await _final.LoadAsync(models.GetPath(SelectedModel), cancellationToken);

        if (UseDraft)
            _draft = await TryLoadDraftAsync(cancellationToken);

        _loadedKey = LoadKey;
        // When the final model is on the CPU too, the draft may only use time the final model leaves idle.
        _diagnostics.Description = $"model={SelectedModel.Key} backend={_final.Backend} draft={(_draft is null ? "off" : DraftModel.Key)}";
        Session = new DictationSession(recorder, _final, _draft, draftOnlyWhenIdle: _final.Backend != "Vulkan", _diagnostics,
            draftLanguage: DraftModel.UrduOnly ? SpeechLanguage.Urdu.Code : null, fixText: PolishText);
    }

    /// <summary>Applies the user's "My words" corrections to recognized text.</summary>
    public string ApplyWordFixes(string text) => WordFixes.Apply(text, Settings.WordFixes);

    /// <summary>"My words" corrections, then spoken punctuation if it is on.</summary>
    public string PolishText(string text, string languageCode)
    {
        text = ApplyWordFixes(text);
        return Settings.VoicePunctuation ? VoiceCommands.Apply(text, languageCode) : text;
    }

    /// <summary>Teaches a correction (replacing an earlier one for the same words). Returns false if either side is empty.</summary>
    public bool AddWordFix(string heard, string correct)
    {
        heard = heard.Trim();
        correct = correct.Trim();
        if (heard.Length == 0 || correct.Length == 0 || heard == correct) return false;
        Settings.WordFixes.RemoveAll(f => string.Equals(f.Heard.Trim(), heard, StringComparison.OrdinalIgnoreCase));
        Settings.WordFixes.Add(new WordFix { Heard = heard, Correct = correct });
        SaveSettings();
        return true;
    }

    public void RemoveWordFix(WordFix fix)
    {
        if (Settings.WordFixes.Remove(fix)) SaveSettings();
    }

    /// <summary>The model "More accurate" uses to read the recorded speech again.</summary>
    public SpeechModel AccurateModelFor(string languageCode) =>
        languageCode == SpeechLanguage.Urdu.Code ? SpeechModel.UrduAccurate : SpeechModel.Turbo;

    /// <summary>The more accurate model for this language is not on this computer yet but can be downloaded.</summary>
    public bool ImproveNeedsDownload(string languageCode)
    {
        var accurate = AccurateModelFor(languageCode);
        return accurate != SelectedModel && !models.IsDownloaded(accurate) && accurate.CanDownload;
    }

    /// <summary>Whether a more accurate model than the one writing the text is installed for this language.</summary>
    public bool CanImprove(string languageCode)
    {
        var accurate = AccurateModelFor(languageCode);
        return accurate != SelectedModel && models.IsDownloaded(accurate);
    }

    /// <summary>
    /// Reads each recorded utterance again with the accurate model and reports its new text. The accurate
    /// model is unloaded a few minutes after use, so the app stays light the rest of the time.
    /// </summary>
    public async Task ImproveAsync(
        IReadOnlyList<(float[] Samples, string Language)> utterances,
        Func<int, string, Task> improved, CancellationToken cancellationToken = default)
    {
        if (utterances.Count == 0) return;
        var recognizer = await GetAccurateAsync(AccurateModelFor(utterances[0].Language), cancellationToken);
        try
        {
            for (int i = 0; i < utterances.Count; i++)
            {
                var (samples, language) = utterances[i];
                double seconds = samples.Length / (double)IAudioRecorder.SampleRate;
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                var text = new System.Text.StringBuilder();
                await foreach (string segment in recognizer.TranscribeAsync(samples, language, cancellationToken))
                    text.Append(segment).Append(' ');
                string better = TextCleanup.Clean(text.ToString()).Trim();
                var took = DiagnosticLog.Since(started);
                _diagnostics.Improved(i, utterances.Count, seconds, took, better);
                Settings.ImproveSecondsPerSecond = took.TotalSeconds / Math.Max(1, seconds);
                await improved(i, PolishText(better, language));
            }
            SaveSettings();
        }
        finally
        {
            ScheduleAccurateUnload();
        }
    }

    /// <summary>Seconds "more accurate" needed per second of speech last time, if known.</summary>
    public double? ImproveSecondsPerSecond => Settings.ImproveSecondsPerSecond > 0 ? Settings.ImproveSecondsPerSecond : null;

    /// <summary>
    /// Starts loading the accurate model in the background (e.g. when the user stops speaking), so
    /// "more accurate" can start at once. Loading took 15-20 s on a slow laptop.
    /// </summary>
    public void PrepareImprove(string languageCode)
    {
        if (!CanImprove(languageCode)) return;
        _ = GetAccurateAsync(AccurateModelFor(languageCode), CancellationToken.None).ContinueWith(
            _ => ScheduleAccurateUnload(), TaskScheduler.Default);
    }

    // The accurate model is large (about 1.2 GB in memory), so it is kept only for a few minutes after use.
    private static readonly TimeSpan AccurateKeepAlive = TimeSpan.FromMinutes(3);
    private readonly SemaphoreSlim _accurateLock = new(1, 1);
    private ISpeechRecognizer? _accurate;
    private SpeechModel? _accurateModel;
    private CancellationTokenSource? _accurateUnload;

    private async Task<ISpeechRecognizer> GetAccurateAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        await _accurateLock.WaitAsync(cancellationToken);
        try
        {
            _accurateUnload?.Cancel();
            if (_accurate is not null && _accurateModel == model) return _accurate;
            if (_accurate is not null) await _accurate.DisposeAsync();
            _accurate = null;

            var recognizer = createRecognizer(
                GpuEnabled, Settings.GpuDevice, Math.Max(1, Environment.ProcessorCount / 2), GpuEnabled);
            await recognizer.LoadAsync(models.GetPath(model), cancellationToken);
            (_accurate, _accurateModel) = (recognizer, model);
            return recognizer;
        }
        finally
        {
            _accurateLock.Release();
        }
    }

    private void ScheduleAccurateUnload()
    {
        var cancel = new CancellationTokenSource();
        Interlocked.Exchange(ref _accurateUnload, cancel)?.Cancel();
        _ = Task.Delay(AccurateKeepAlive, cancel.Token).ContinueWith(async t =>
        {
            if (t.IsCanceled) return;
            await _accurateLock.WaitAsync();
            try
            {
                if (cancel.IsCancellationRequested || _accurate is null) return;
                await _accurate.DisposeAsync();
                _accurate = null;
                _accurateModel = null;
            }
            finally
            {
                _accurateLock.Release();
            }
        }, TaskScheduler.Default);
    }
    private async Task<ISpeechRecognizer?> TryLoadDraftAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!models.IsDownloaded(DraftModel))
                await models.DownloadAsync(DraftModel, progress: null, cancellationToken);

            // The draft always runs on the CPU: sharing the GPU with the final model made both
            // about 2.5x slower in testing, while CPU + GPU run side by side without slowing the final text.
            var draft = createRecognizer(false, Settings.GpuDevice, 2, GpuEnabled);
            await draft.LoadAsync(models.GetPath(DraftModel), cancellationToken);
            return draft;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            DraftProblem = $"Live preview is off: {ex.Message}";
            return null;
        }
    }
}
