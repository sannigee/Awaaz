using System.Text.RegularExpressions;

namespace Awaaz.Core;

/// <summary>A correction the user taught the app: whenever <see cref="Heard"/> is written, write <see cref="Correct"/>.</summary>
public sealed class WordFix
{
    public string Heard { get; set; } = string.Empty;

    public string Correct { get; set; } = string.Empty;
}

public static class WordFixes
{
    /// <summary>
    /// Replaces each taught word or phrase where it stands as a whole word (not inside a longer word),
    /// ignoring English letter case. Longer phrases go first, so "Gee APP" wins over "APP".
    /// </summary>
    public static string Apply(string text, IReadOnlyList<WordFix> fixes)
    {
        if (text.Length == 0 || fixes.Count == 0) return text;
        foreach (var fix in fixes.Where(f => f.Heard.Trim().Length > 0).OrderByDescending(f => f.Heard.Trim().Length))
            text = Pattern(fix.Heard).Replace(text, fix.Correct.Trim().Replace("$", "$$"));
        return text;
    }

    // Spaces in the taught phrase match any run of spaces. A "word" edge is anything that is not a letter,
    // a mark (Urdu diacritics are marks) or a digit.
    private static Regex Pattern(string heard)
    {
        var words = heard.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Regex.Escape);
        return new Regex(@"(?<![\p{L}\p{M}\p{N}])" + string.Join(@"\s+", words) + @"(?![\p{L}\p{M}\p{N}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
