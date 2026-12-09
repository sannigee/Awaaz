using System.Text.RegularExpressions;

namespace Awaaz.Core;

/// <summary>
/// Spoken punctuation: saying "فل سٹاپ" writes ۔, "نئی لائن" starts a new line, and so on. Urdu text gets
/// Urdu marks (۔ ، ؟); other languages get Latin ones. English command words work in Urdu too, because
/// people often say "full stop" or "comma" while speaking Urdu.
/// </summary>
public static class VoiceCommands
{
    /// <param name="Urdu">How the model may write the command in Urdu script (several spellings).</param>
    /// <param name="English">The command in English.</param>
    /// <param name="UrduMark">What is written for Urdu text.</param>
    /// <param name="LatinMark">What is written for other languages.</param>
    public sealed record Command(string[] Urdu, string[] English, string UrduMark, string LatinMark);

    public static IReadOnlyList<Command> All { get; } =
    [
        // Longer phrases first, so "نیا پیراگراف" is not taken for something shorter.
        new(["نیا پیراگراف", "نیا پیرا گراف", "نیا پیرا"], ["new paragraph"], "\n\n", "\n\n"),
        // Spellings seen in testing: Whisper writes the English loan words as one word ("فلسٹاپ"), and with a
        // muffled microphone hears "full stop" as "پولٹ سٹاف" (Urdu fast) or "پول اسٹاف" (Urdu accurate). The
        // accurate model also writes "سوالیہ نشان" as "سوالیاں نشان" or "سوال یا نشان"; without those, a mark
        // written by Urdu fast disappeared when the accurate model corrected the sentence.
        new(["نئی لائن", "نئی سطر", "نیو لائن", "نیولائن"], ["new line"], "\n", "\n"),
        new(["فل سٹاپ", "فل اسٹاپ", "فُل سٹاپ", "فُل اسٹاپ", "فل سٹاب", "فلسٹاپ", "فلاسٹاپ", "فل سٹاف", "فل اسٹاف",
             "پول سٹاپ", "پول اسٹاپ", "پول سٹاف", "پول اسٹاف", "پولٹ سٹاف", "پولٹ سٹاپ"], ["full stop", "period"], "۔", "."),
        new(["سوالیہ نشان", "سوال کا نشان", "سوالیاں نشان", "سوالیا نشان", "سوال یا نشان"], ["question mark"], "؟", "?"),
        new(["کوما", "کومہ", "کاما", "کامہ"], ["comma"], "،", ","),
    ];

    private static readonly Dictionary<bool, (Regex Pattern, string Mark)[]> Patterns = new()
    {
        [true] = Build(urdu: true),
        [false] = Build(urdu: false),
    };

    // Marks the model may already have put right after a spoken command ("فل سٹاپ۔"); they are dropped.
    private const string StrayMarks = @"[ \t.,?!۔،؟]*";

    private static (Regex, string)[] Build(bool urdu) =>
        All.SelectMany(c => (urdu ? c.Urdu.Concat(c.English) : c.English)
                .Select(phrase => (Pattern(phrase, replacesMarkBefore: !c.UrduMark.StartsWith('\n')),
                    urdu ? c.UrduMark : c.LatinMark)))
            .OrderByDescending(p => p.Item1.ToString().Length)
            .ToArray();

    // A spoken mark also replaces a mark the model put just before the command ("ہوں، فل سٹاپ" is "ہوں۔", not
    // "ہوں،۔"); a new line keeps it, since that ends the sentence.
    private static Regex Pattern(string phrase, bool replacesMarkBefore)
    {
        var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
        return new Regex((replacesMarkBefore ? StrayMarks : @"[ \t]*") + @"(?<![\p{L}\p{M}\p{N}])" +
            string.Join(@"\s+", words) + @"(?![\p{L}\p{M}\p{N}])" + StrayMarks,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    /// <summary>Replaces spoken punctuation commands in <paramref name="text"/> with the marks they stand for.</summary>
    public static string Apply(string text, string languageCode)
    {
        if (text.Length == 0) return text;
        foreach (var (pattern, mark) in Patterns[languageCode == SpeechLanguage.Urdu.Code])
            text = pattern.Replace(text, mark.StartsWith('\n') ? mark : mark + " ");
        // No spaces at the start or end of a line.
        text = Regex.Replace(text, @"[ \t]*\n[ \t]*", "\n");
        return text.Trim(' ', '\t');
    }

    /// <summary>
    /// Whether <paramref name="next"/> should be joined to the text before it without a space: it starts
    /// with a punctuation mark or a new line, or the text before ends with a new line.
    /// </summary>
    public static bool JoinsWithoutSpace(string before, string next) =>
        before.Length == 0 || char.IsWhiteSpace(before[^1]) ||
        (next.Length > 0 && (next[0] == '\n' || ".,?!۔،؟".Contains(next[0])));
}
