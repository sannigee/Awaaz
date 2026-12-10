using System.Text.Json;

namespace Awaaz.Core;

/// <summary>User preferences, stored as JSON in the app data folder.</summary>
public sealed class AppSettings
{
    public string LanguageCode { get; set; } = SpeechLanguage.Urdu.Code;

    /// <summary>A model key, or <see cref="SpeechService.AutoModelKey"/> to pick one that suits the computer.</summary>
    public string ModelKey { get; set; } = SpeechService.AutoModelKey;

    public bool UseGpu { get; set; } = true;

    /// <summary>Show a quick draft from a small model while speaking; the accurate text replaces it.</summary>
    public bool LiveDraft { get; set; } = true;

    /// <summary>Keep the microphone open while the app runs, so the first words are not lost to its start-up noise.</summary>
    public bool KeepMicrophoneReady { get; set; } = true;

    /// <summary>The name of the microphone to record from; null uses the Windows default microphone.</summary>
    public string? Microphone { get; set; }

    /// <summary>
    /// Whether Awaaz shows its own Urdu keyboard in Urdu fields: null shows it only when Windows has no Urdu
    /// keyboard; the user's close (false) or show (true) is kept.
    /// </summary>
    public bool? UrduOnScreenKeyboard { get; set; }

    /// <summary>
    /// Translate through the online service (more accurate, both directions; the text is sent over the
    /// internet) instead of on this computer (Urdu to English only).
    /// </summary>
    public bool TranslateOnline { get; set; } = true;

    /// <summary>Translate while the user types (after a short pause), instead of only when Translate is pressed.</summary>
    public bool TranslateLive { get; set; } = true;

    /// <summary>
    /// Online dictation: when the internet is there, each sentence is corrected by Gemini (the audio is sent to
    /// Google) instead of the accurate model on this computer; without it, dictation stays fully offline.
    /// </summary>
    public bool OnlineDictation { get; set; }

    /// <summary>Online translation through Gemini (the user's key) instead of the free Google Translate endpoint.</summary>
    public bool TranslateWithGemini { get; set; }

    /// <summary>The Gemini model for online dictation (see <see cref="OnlineSpeech.DefaultModel"/>).</summary>
    public string GeminiModel { get; set; } = OnlineSpeech.DefaultModel;

    public int GpuDevice { get; set; }

    public double FontScale { get; set; } = 1.0;

    /// <summary>Measured speed of "more accurate" on this computer (seconds per second of speech); 0 = not yet known.</summary>
    public double ImproveSecondsPerSecond { get; set; }

    /// <summary>Words the model keeps getting wrong, with the user's correction ("My words").</summary>
    public List<WordFix> WordFixes { get; set; } = [];

    /// <summary>Spoken punctuation: "فل سٹاپ" writes ۔, "نئی لائن" starts a new line (see <see cref="VoiceCommands"/>).</summary>
    public bool VoicePunctuation { get; set; } = true;

    /// <summary>
    /// Every finished sentence is read again by the accurate model in the background and corrected in
    /// place, so the live text becomes accurate a few seconds after it appears.
    /// </summary>
    public bool AutoCorrect { get; set; } = true;

    /// <summary>
    /// When the user stops speaking, what they said is read again as "Further accurate" does (long passages,
    /// the most accurate settings), without pressing the button; starting to speak again stops it.
    /// </summary>
    public bool FurtherAccurateWhenStopped { get; set; } = true;

    /// <summary>
    /// Keyboard shortcut that starts and stops dictation into whichever app has the cursor, from anywhere
    /// in Windows; one of <see cref="TypingHotkeys"/>, or empty for off.
    /// </summary>
    public string TypingHotkey { get; set; } = TypingHotkeys[0];

    public static readonly string[] TypingHotkeys = ["Ctrl+Shift+Space", "Ctrl+Alt+Space", "Ctrl+Shift+U", "F9"];

    public static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings();
        }
        catch (JsonException)
        {
            // A corrupt settings file should not stop the app from starting.
        }
        return new AppSettings();
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }
}
