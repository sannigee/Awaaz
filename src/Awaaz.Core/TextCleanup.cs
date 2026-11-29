namespace Awaaz.Core;

/// <summary>Repairs typical speech-model glitches in recognized text.</summary>
public static class TextCleanup
{
    /// <summary>
    /// Cuts runaway loops: a single word repeated more than twice ("بو بو بو بو …"), or a phrase of
    /// three or more words repeated back to back, is kept once.
    /// </summary>
    public static string CollapseRepeats(string text)
    {
        // A segment can start with a broken byte-level token (shown as "�") or a stray quote/colon.
        text = text.Replace("�", string.Empty).TrimStart(' ', '\'', '"', ':', '-');
        var words = new List<string>(text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

        var kept = new List<string>(words.Count);
        foreach (string word in words)
        {
            if (kept.Count >= 2 && kept[^1] == word && kept[^2] == word) continue;
            kept.Add(word);

            // If the last n words equal the n words before them, drop the second copy.
            for (int n = 3; n * 2 <= kept.Count; n++)
            {
                if (SameWords(kept, kept.Count - 2 * n, kept.Count - n, n))
                {
                    kept.RemoveRange(kept.Count - n, n);
                    break;
                }
            }
        }
        return string.Join(' ', kept);
    }

    private static bool SameWords(List<string> words, int first, int second, int count)
    {
        for (int i = 0; i < count; i++)
        {
            if (words[first + i] != words[second + i]) return false;
        }
        return true;
    }
}

