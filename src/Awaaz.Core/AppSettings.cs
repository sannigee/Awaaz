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

    public int GpuDevice { get; set; }

    public double FontScale { get; set; } = 1.0;

    /// <summary>Measured speed of "more accurate" on this computer (seconds per second of speech); 0 = not yet known.</summary>
    public double ImproveSecondsPerSecond { get; set; }

    /// <summary>Words the model keeps getting wrong, with the user's correction ("My words").</summary>
    public List<WordFix> WordFixes { get; set; } = [];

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
