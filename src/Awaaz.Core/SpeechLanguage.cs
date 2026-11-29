namespace Awaaz.Core;

/// <summary>A language the user can dictate in. <see cref="Code"/> is the Whisper language code.</summary>
public sealed record SpeechLanguage(string Code, string EnglishName, string NativeName, bool IsRightToLeft)
{
    public const string AutoDetectCode = "auto";

    public static readonly SpeechLanguage AutoDetect = new(AutoDetectCode, "Detect automatically", "خودکار", false);
    public static readonly SpeechLanguage Urdu = new("ur", "Urdu", "اردو", true);
    public static readonly SpeechLanguage English = new("en", "English", "English", false);

    public static IReadOnlyList<SpeechLanguage> All { get; } =
    [
        Urdu,
        English,
        new("ar", "Arabic", "العربية", true),
        new("fa", "Persian", "فارسی", true),
        new("ps", "Pashto", "پښتو", true),
        new("sd", "Sindhi", "سنڌي", true),
        new("hi", "Hindi", "हिन्दी", false),
        AutoDetect,
    ];

    public static SpeechLanguage FromCode(string? code) =>
        All.FirstOrDefault(l => l.Code == code) ?? Urdu;
}
