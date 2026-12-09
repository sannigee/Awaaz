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
    AppPaths paths, ModelStore models, IAudioRecorder recorder, RecognizerFactory createRecognizer, DeviceInfo device,
    OnlineSpeech online)
{
    /// <summary>Settings value meaning "pick the model that suits this computer and language".</summary>
    public const string AutoModelKey = "auto";

    /// <summary>
    /// The fast model that writes the live preview while the user is still talking: the writing model itself
    /// when it keeps up with speech, otherwise the Urdu-trained fast one when the writing model is Urdu-only
    /// and that one is installed, otherwise the generic base model.
    /// </summary>
    public SpeechModel DraftModel =>
        WriterModel.KeepsUp ? WriterModel
        : WriterModel.UrduOnly && models.IsDownloaded(SpeechModel.UrduFast) ? SpeechModel.UrduFast : SpeechModel.Base;

    private readonly DiagnosticLog _diagnostics = new(paths.Diagnostics);
    private ISpeechRecognizer? _final;
    private ISpeechRecognizer? _draft;
    private string? _loadedKey;

    public AppSettings Settings { get; } = AppSettings.Load(paths.Settings);

    public ModelStore Models => models;

    public bool IsAutomatic => Settings.ModelKey == AutoModelKey;

    public SpeechModel SelectedModel => IsAutomatic ? RecommendedModel : SpeechModel.FromKey(Settings.ModelKey);

    /// <summary>
    /// The model that writes the text as the user speaks. Without a strong graphics card the accurate Urdu
    /// models read slower than speech (each phrase appeared about 4 s after it was spoken, uncorrected), so
    /// there Urdu fast writes and the chosen accurate model corrects each sentence, together with the ones
    /// before it, a few seconds later.
    /// </summary>
    public SpeechModel WriterModel =>
        SelectedModel.IsUrduAccurate && !device.IsStrong && models.IsDownloaded(SpeechModel.UrduFast)
            ? SpeechModel.UrduFast
            : SelectedModel;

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

    // A slower model gets a second, fast one that writes a draft while the user talks.
    private bool UseDraft => Settings.LiveDraft && !WriterModel.KeepsUp;

    // A model that keeps up with speech shows the sentence being spoken itself, at moments when it has no
    // finished sentence to write, so words appear while the user talks without a second model in memory.
    private bool PreviewWithWriter => Settings.LiveDraft && WriterModel.KeepsUp;

    // Models that keep up with speech run on the CPU: that works on any computer, needs no graphics
    // driver, and in testing Urdu fast was already 2x faster than speech there.
    private bool UseGpu => GpuEnabled && !WriterModel.KeepsUp;

    // The graphics card is used when allowed and when it is faster than the processor (see DeviceInfo.GpuHelps).
    private bool GpuEnabled => Settings.UseGpu && device.GpuHelps;

    private string LoadKey => $"{WriterModel.Key}|{UseDraft}|{PreviewWithWriter}|{DraftModel.Key}";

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

    /// <summary>Loads the model that writes (if downloaded) and the draft model, replacing previously loaded ones.</summary>
    public async Task LoadSelectedModelAsync(CancellationToken cancellationToken = default)
    {
        if (_loadedKey == LoadKey || !models.IsDownloaded(WriterModel)) return;

        if (Session is not null) await Session.CancelAsync();
        if (_final is not null) await _final.DisposeAsync();
        if (_draft is not null) await _draft.DisposeAsync();
        _final = _draft = null;
        DraftProblem = null;

        // Leave a couple of cores for the draft model so the preview keeps up.
        int cores = Math.Max(1, Environment.ProcessorCount / 2);
        _final = createRecognizer(UseGpu, Settings.GpuDevice, UseDraft ? Math.Max(1, cores - 1) : cores, GpuEnabled);
        await _final.LoadAsync(models.GetPath(WriterModel), cancellationToken);

        if (UseDraft)
            _draft = await TryLoadDraftAsync(cancellationToken);
        // Shared with the writer, so it is not disposed separately (_draft stays null).
        var preview = _draft ?? (PreviewWithWriter ? _final : null);

        _loadedKey = LoadKey;
        var corrector = AccurateModelFor(Settings.LanguageCode, live: true);
        _diagnostics.Description = $"model={WriterModel.Key} backend={_final.Backend} " +
            $"draft={(preview is null ? "off" : DraftModel.Key)} corrects={(!Settings.AutoCorrect || !CanImprove(Settings.LanguageCode) ? "off"
                : OnlineCorrects(Settings.LanguageCode) ? $"gemini (online), here: {corrector.Key}" : corrector.Key)}";
        // When the draft shares the processor (or the very model) with the final text, it may only use time
        // the final model leaves idle.
        Session = new DictationSession(recorder, _final, preview, draftOnlyWhenIdle: preview == _final || _final.Backend != "Vulkan",
            _diagnostics, draftLanguage: DraftModel.UrduOnly ? SpeechLanguage.Urdu.Code : null, fixText: PolishText);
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

    /// <summary>
    /// The model that reads the recorded speech again: for "Further accurate", or with <paramref name="live"/>
    /// for the corrections made while dictating. Without a graphics card the accurate Urdu model runs on the
    /// processor, where its light version reads about 30% faster with a few more mistakes: corrections while
    /// dictating then use the light version when it is installed, "Further accurate" the full one, and the
    /// light one is what gets downloaded. Whichever version is installed is used rather than downloading another.
    /// When the user chose one of the accurate models, that one does both.
    /// </summary>
    public SpeechModel AccurateModelFor(string languageCode, bool live = false)
    {
        if (languageCode != SpeechLanguage.Urdu.Code) return SpeechModel.Turbo;
        SpeechModel full = SpeechModel.UrduAccurate, light = SpeechModel.UrduAccurateLight;
        // An accurate model chosen in Settings is the one that corrects (see WriterModel).
        if (SelectedModel.IsUrduAccurate)
            return Installed(SelectedModel, SelectedModel == full ? light : full) ?? SelectedModel;
        if (GpuEnabled) return Installed(full, light) ?? full;
        return (live ? Installed(light, full) : Installed(full, light)) ?? light;
    }

    private SpeechModel? Installed(params SpeechModel[] choices) => choices.FirstOrDefault(models.IsDownloaded);

    // The text is already written by an accurate Urdu model, so reading it again with the other version adds nothing.
    private bool WritesWithAccurate(SpeechModel accurate) =>
        accurate == WriterModel || accurate.IsUrduAccurate && WriterModel.IsUrduAccurate;

    /// <summary>The more accurate model for this language is not on this computer yet but can be downloaded.</summary>
    public bool ImproveNeedsDownload(string languageCode)
    {
        if (OnlineCorrects(languageCode)) return false;
        var accurate = AccurateModelFor(languageCode);
        return !WritesWithAccurate(accurate) && !models.IsDownloaded(accurate) && accurate.CanDownload;
    }

    /// <summary>Whether the text can be read again more accurately: online, or with a model installed here.</summary>
    public bool CanImprove(string languageCode) => OnlineCorrects(languageCode) || CanImproveHere(languageCode);

    // A more accurate model than the one writing the text is installed for this language.
    private bool CanImproveHere(string languageCode)
    {
        var accurate = AccurateModelFor(languageCode);
        return !WritesWithAccurate(accurate) && models.IsDownloaded(accurate);
    }

    // ---- Online dictation (see OnlineSpeech) ----

    public OnlineSpeech Online
    {
        get
        {
            online.Model = Settings.GeminiModel;
            return online;
        }
    }

    /// <summary>
    /// Sentences are corrected online now: online dictation is on, a Gemini key is set, and reading online is not
    /// paused after an error (no internet, the free limit reached). Otherwise the models on this computer do it.
    /// </summary>
    public bool OnlineCorrects(string languageCode) =>
        Settings.OnlineDictation && languageCode != SpeechLanguage.AutoDetectCode && Online.Available;

    public void SetOnlineDictation(bool on)
    {
        Settings.OnlineDictation = on;
        SaveSettings();
    }

    /// <summary>Stores the Gemini key (null removes it) and the model it was checked with.</summary>
    public void SetGeminiKey(string? key, string? model = null)
    {
        online.SetKey(key);
        if (model is not null) Settings.GeminiModel = model;
        if (key is null) Settings.OnlineDictation = false;
        SaveSettings();
    }

    /// <summary>
    /// Corrections while dictating use the full accurate model on the processor because the light one is not
    /// installed; downloading it (see <see cref="SpeechModel.UrduAccurateLight"/>) makes them faster.
    /// </summary>
    public bool CanSpeedUpCorrections(string languageCode) =>
        CanImproveHere(languageCode) && AccurateModelFor(languageCode, live: true) == SpeechModel.UrduAccurate
        && !SelectedModel.IsUrduAccurate && !GpuEnabled && SpeechModel.UrduAccurateLight.CanDownload;

    /// <summary>
    /// Reads each recorded utterance again and reports its new text: online with Gemini when online dictation
    /// is on and works (see <see cref="OnlineCorrects"/>), otherwise, and for any passage that fails online, with
    /// the accurate model on this computer (<paramref name="live"/>: the one for corrections while dictating).
    /// A passage that can be read neither way is not reported. The model is unloaded a few minutes after use,
    /// so the app stays light the rest of the time.
    /// </summary>
    public async Task ImproveAsync(
        IReadOnlyList<(float[] Samples, string Language)> utterances,
        Func<int, string, Task> improved, bool live = false, CancellationToken cancellationToken = default)
    {
        if (utterances.Count == 0) return;
        var model = AccurateModelFor(utterances[0].Language, live);
        bool here = CanImproveHere(utterances[0].Language);
        // The speed is shown as an estimate for "Further accurate", so only its own model's speed counts.
        bool measure = here && model == AccurateModelFor(utterances[0].Language);
        bool locked = false;
        ISpeechRecognizer? recognizer = null;
        try
        {
            for (int i = 0; i < utterances.Count; i++)
            {
                var (samples, language) = utterances[i];
                double seconds = samples.Length / (double)IAudioRecorder.SampleRate;
                long started = System.Diagnostics.Stopwatch.GetTimestamp();
                string? better = null;
                if (OnlineCorrects(language))
                {
                    try
                    {
                        better = await Online.TranscribeAsync(samples, language, cancellationToken);
                        _diagnostics.Improved(i, utterances.Count, seconds, DiagnosticLog.Since(started), better, "gemini:" + Online.Model);
                    }
                    catch (OnlineSpeechException ex)
                    {
                        _diagnostics.Note($"online {i + 1}/{utterances.Count} failed, read here instead: {ex.Message}");
                    }
                }
                if (better is null && here)
                {
                    if (!locked)
                    {
                        // Held while reading, so the model cannot be swapped for the other version halfway.
                        await _accurateLock.WaitAsync(cancellationToken);
                        locked = true;
                        recognizer = await LoadAccurateAsync(model, cancellationToken);
                    }
                    started = System.Diagnostics.Stopwatch.GetTimestamp();
                    var text = new System.Text.StringBuilder();
                    // "Further accurate" is asked for and waited for, so it reads with the most accurate settings.
                    await foreach (string segment in recognizer!.TranscribePassageAsync(samples, language, mostAccurate: !live, cancellationToken))
                        text.Append(segment).Append(' ');
                    better = TextCleanup.Clean(text.ToString()).Trim();
                    var took = DiagnosticLog.Since(started);
                    _diagnostics.Improved(i, utterances.Count, seconds, took, better, model.Key);
                    if (measure) Settings.ImproveSecondsPerSecond = took.TotalSeconds / Math.Max(1, seconds);
                }
                if (better is not null) await improved(i, PolishText(better, language));
            }
            if (measure && locked) SaveSettings();
        }
        finally
        {
            if (locked)
            {
                _accurateLock.Release();
                ScheduleAccurateUnload();
            }
        }
    }

    /// <summary>Seconds "more accurate" needed per second of speech last time, if known.</summary>
    public double? ImproveSecondsPerSecond => Settings.ImproveSecondsPerSecond > 0 ? Settings.ImproveSecondsPerSecond : null;

    /// <summary>
    /// Starts loading the accurate model in the background (<paramref name="live"/>: the one for corrections
    /// while dictating, when the user starts speaking; otherwise the one for "Further accurate", when they
    /// stop), so it can start at once. Loading took 15-20 s on a slow laptop.
    /// </summary>
    public void PrepareImprove(string languageCode, bool live = false)
    {
        // Online the large model is only loaded if a sentence cannot be read online, which saves about 1 GB.
        if (!CanImproveHere(languageCode) || OnlineCorrects(languageCode)) return;
        var model = AccurateModelFor(languageCode, live);
        _ = Task.Run(async () =>
        {
            await _accurateLock.WaitAsync();
            try
            {
                await LoadAccurateAsync(model, CancellationToken.None);
            }
            finally
            {
                _accurateLock.Release();
                ScheduleAccurateUnload();
            }
        });
    }

    // The accurate model is large (about 1.2 GB in memory), so it is kept only for a few minutes after use.
    private static readonly TimeSpan AccurateKeepAlive = TimeSpan.FromMinutes(3);
    private readonly SemaphoreSlim _accurateLock = new(1, 1);
    private ISpeechRecognizer? _accurate;
    private SpeechModel? _accurateModel;
    private CancellationTokenSource? _accurateUnload;

    /// <summary>Loads the model, replacing the other accurate model if that one is loaded. Call with the lock held.</summary>
    private async Task<ISpeechRecognizer> LoadAccurateAsync(SpeechModel model, CancellationToken cancellationToken)
    {
        _accurateUnload?.Cancel();
        if (_accurate is not null && _accurateModel == model) return _accurate;
        if (_accurate is not null) await _accurate.DisposeAsync();
        _accurate = null;
        _accurateModel = null;

        var recognizer = createRecognizer(
            GpuEnabled, Settings.GpuDevice, Math.Max(1, Environment.ProcessorCount / 2), GpuEnabled);
        await recognizer.LoadAsync(models.GetPath(model), cancellationToken);
        (_accurate, _accurateModel) = (recognizer, model);
        return recognizer;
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
