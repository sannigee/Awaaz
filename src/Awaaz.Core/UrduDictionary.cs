using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Awaaz.Core;

/// <summary>An Urdu word with its romanization and its meanings in English.</summary>
/// <param name="Commonness">
/// How common the word is in Urdu text: a log probability from the offline translation model's word pieces
/// (پانی -7.8, آب -11.4, نیر -19.4); higher is more common.
/// </param>
public sealed record DictionaryEntry(string Urdu, string? Roman, IReadOnlyList<DictionarySense> Senses, double Commonness = -30);

/// <summary>The meanings of a word as one part of speech ("noun", "verb"…).</summary>
public sealed record DictionarySense(string PartOfSpeech, IReadOnlyList<string> Glosses)
{
    /// <summary>The part of speech in plain words ("adj" is "adjective").</summary>
    public string PartOfSpeechName => PartOfSpeech switch
    {
        "adj" => "adjective",
        "adv" => "adverb",
        "pron" => "pronoun",
        "postp" => "postposition",
        "prep" => "preposition",
        "prep_phrase" => "phrase",
        "intj" => "interjection",
        "num" => "number",
        "conj" => "conjunction",
        "det" => "determiner",
        "name" => "name",
        "character" => "letter",
        "punct" => "punctuation",
        "combining_form" => "word part",
        _ => PartOfSpeech.Replace('_', ' '),
    };
}

/// <summary>How a search found a word.</summary>
public enum DictionaryMatchKind
{
    /// <summary>The Urdu word, or a form of it, typed in Urdu script.</summary>
    Urdu,
    /// <summary>The word typed in Roman Urdu ("pani", "baap").</summary>
    Roman,
    /// <summary>An English word in its meanings ("water").</summary>
    English,
}

/// <param name="Form">The inflected form that was typed ("باپوں" for "باپ"), when it was not the word itself.</param>
public sealed record DictionaryMatch(DictionaryEntry Entry, DictionaryMatchKind Kind, string? Form = null);

/// <summary>
/// What a lookup found. <see cref="ShownFor"/> is set when the words were found for a near form of what was typed:
/// the base word ("run" for "running", "خوبصورت" for "خوبصورتی") or a spelling one or two letters away ("simple"
/// for "simpel").
/// </summary>
public sealed record DictionaryLookup(IReadOnlyList<DictionaryMatch> Matches, string? ShownFor = null);

/// <summary>
/// Offline Urdu–English word list: about 7,900 Urdu words with English meanings and 30,000 inflected forms, from
/// English Wiktionary (CC BY-SA 4.0) as extracted by kaikki.org (built by tools/DictionaryBuilder). Searches an
/// Urdu word (also an inflected form, and without the exact vowel marks), Roman Urdu spelled loosely ("pani",
/// "paani" and "pānī" alike), or an English word in the meanings.
/// </summary>
public sealed class UrduDictionary
{
    private const string Resource = "Awaaz.Core.ur-en.json.gz";

    private static Task<UrduDictionary>? _loading;

    private readonly DictionaryEntry[] _entries;
    private readonly string[] _urduKeys;
    private readonly string[] _romanKeys;
    private readonly Dictionary<string, List<int>> _byUrdu = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _byRoman = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<int>> _forms = new(StringComparer.Ordinal);

    // Places and people. Wiktionary tags some as nouns ("گیا": "Gaya (a city in Bihar, India)"), but their
    // meanings start with a capital letter, unlike ordinary words ("water", "to go").
    private readonly bool[] _isName;

    private readonly Dictionary<string, int> _englishWords = new(StringComparer.Ordinal);

    public string Source { get; }
    public string License { get; }
    public int Count => _entries.Length;

    /// <summary>Loads the word list shipped with the app once, off the calling thread.</summary>
    public static Task<UrduDictionary> LoadAsync() =>
        _loading ??= Task.Run(() =>
        {
            using var stream = typeof(UrduDictionary).Assembly.GetManifestResourceStream(Resource)
                ?? throw new InvalidOperationException($"The word list ({Resource}) is missing from Awaaz.Core.");
            return Read(stream);
        });

    /// <summary>Reads a word list in the format tools/DictionaryBuilder writes (gzip-compressed JSON).</summary>
    public static UrduDictionary Read(Stream gzipJson)
    {
        using var gz = new GZipStream(gzipJson, CompressionMode.Decompress);
        using var doc = JsonDocument.Parse(gz);
        var root = doc.RootElement;
        var entries = root.GetProperty("words").EnumerateArray().Select(w => new DictionaryEntry(
            w.GetProperty("w").GetString()!,
            w.TryGetProperty("r", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null,
            w.GetProperty("s").EnumerateArray().Select(s => new DictionarySense(
                s.GetProperty("p").GetString()!,
                s.GetProperty("g").EnumerateArray().Select(g => g.GetString()!).ToArray())).ToArray(),
            w.TryGetProperty("f", out var f) && f.ValueKind == JsonValueKind.Number ? f.GetDouble() : -30)).ToArray();
        // A form's word is a string, or an array when it is a form of several words.
        var forms = root.GetProperty("forms").EnumerateObject()
            .SelectMany(f => f.Value.ValueKind == JsonValueKind.Array
                ? f.Value.EnumerateArray().Select(w => (f.Name, w.GetString()!))
                : [(f.Name, f.Value.GetString()!)])
            .ToList();
        return new UrduDictionary(entries, forms,
            root.TryGetProperty("source", out var source) ? source.GetString() ?? "" : "",
            root.TryGetProperty("license", out var license) ? license.GetString() ?? "" : "");
    }

    private UrduDictionary(DictionaryEntry[] entries, IEnumerable<(string Form, string Word)> forms, string source, string license)
    {
        _entries = entries;
        Source = source;
        License = license;
        _urduKeys = new string[entries.Length];
        _romanKeys = new string[entries.Length];
        for (int i = 0; i < entries.Length; i++)
        {
            _urduKeys[i] = UrduKey(entries[i].Urdu);
            _romanKeys[i] = entries[i].Roman is { } roman ? RomanKey(roman) : "";
            Add(_byUrdu, _urduKeys[i], i);
            if (_romanKeys[i].Length > 0) Add(_byRoman, _romanKeys[i], i);
        }
        _isName = entries.Select(e => e.Senses.All(s => s.PartOfSpeech == "name" ||
            s.Glosses.All(g => g.Length > 0 && char.IsUpper(g[0])))).ToArray();
        foreach (var (form, word) in forms)
        {
            if (!_byUrdu.TryGetValue(UrduKey(word), out var index)) continue;
            string key = UrduKey(form);
            if (!_forms.TryGetValue(key, out var words)) _forms[key] = words = [];
            if (!words.Contains(index[0])) words.Add(index[0]);
        }
        // The English words of all meanings, with how many entries use each, for spelling mistakes.
        foreach (var entry in entries)
            foreach (string w in entry.Senses.SelectMany(s => s.Glosses)
                         .SelectMany(g => Regex.Matches(g.ToLowerInvariant(), "[a-z]{3,}").Select(m => m.Value)).Distinct())
                _englishWords[w] = _englishWords.GetValueOrDefault(w) + 1;

        static void Add(Dictionary<string, List<int>> map, string key, int index)
        {
            if (!map.TryGetValue(key, out var list)) map[key] = list = [];
            list.Add(index);
        }
    }

    /// <summary>
    /// Looks a word up as <see cref="Search"/> does, and when that finds nothing close, tries near forms of it so a
    /// meaning still comes: for Urdu the word without one to three letters at its end ("خوبصورتی" → "خوبصورت"); for
    /// English its base form ("running" → "run", "books" → "book"), then the nearest English word of the meanings
    /// within one or two letters ("simpel" → "simple").
    /// </summary>
    public DictionaryLookup Find(string query, int max = 30)
    {
        query = query.Trim();
        var direct = Search(query, max);
        if (query.Length == 0) return new(direct);

        if (IsUrduScript(query))
        {
            string key = UrduKey(query);
            bool close = direct.Any(m => m.Form is not null || UrduKey(m.Entry.Urdu) == key);
            if (close || key.Contains(' ')) return new(direct);
            // Endings of up to three letters: ی ے یں وں یاں ئیں گا تے… A stem of at least three letters that is a
            // word or a form. Cutting more found wrong stems ("جہازرانی", shipping, as "جہاز", ship); such words
            // are better translated whole.
            for (int cut = 1; cut <= 3 && key.Length - cut >= 3; cut++)
            {
                string stem = key[..^cut];
                if (!_byUrdu.ContainsKey(stem) && !_forms.ContainsKey(stem)) continue;
                return new(Search(stem, max), stem);
            }
            return new(direct);
        }

        string lower = query.ToLowerInvariant();
        // A meaning that is exactly the word, or the word as Roman Urdu: found.
        if (_byRoman.ContainsKey(RomanKey(query)) || SearchEnglish(lower).Any(e => e.Score < 100)) return new(direct);
        // "books" only appears inside meanings ("account books"), but "book" is a meaning of کتاب.
        foreach (string stem in EnglishStems(lower))
            if (SearchEnglish(stem).Any(e => e.Score < 100)) return new(Search(stem, max), stem);
        // Found inside meanings, or the start of a Roman Urdu word being typed ("kita" for "kitab"): kept.
        string roman = RomanKey(query);
        if (direct.Count > 0 && (SearchEnglish(lower).Count > 0 ||
                                 _romanKeys.Any(k => k.Length > roman.Length && k.StartsWith(roman, StringComparison.Ordinal))))
            return new(direct);
        foreach (string stem in EnglishStems(lower))
            if (SearchEnglish(stem).Count > 0) return new(Search(stem, max), stem);
        // Otherwise only Roman spellings a letter away were found ("watr": سطر); a misspelled English word is likelier.
        if (Nearest(lower) is { } near) return new(Search(near, max), near);
        return new(direct);
    }

    // Base forms of an English word: books → book, studies → study, used → use, stopped → stop, making → make.
    private static IEnumerable<string> EnglishStems(string word)
    {
        if (word.Contains(' ') || word.Length < 4) yield break;
        string[] endings = ["ies", "ied", "ing", "ed", "es", "s", "ly", "est", "er", "ness", "ful", "ment"];
        foreach (string end in endings)
        {
            if (!word.EndsWith(end, StringComparison.Ordinal) || word.Length - end.Length < 2) continue;
            string stem = word[..^end.Length];
            if (end is "ies" or "ied") yield return stem + "y";
            yield return stem;
            if (end is "ing" or "ed" or "er" or "est") yield return stem + "e";
            // A doubled last letter: running → run, stopped → stop.
            if (stem.Length >= 3 && stem[^1] == stem[^2]) yield return stem[..^1];
        }
    }

    // The English word of the meanings closest to a misspelled one: one letter off (or two swapped), or two
    // letters off for long words; the most used of equally close words.
    private string? Nearest(string word)
    {
        if (word.Contains(' ') || word.Length < 4 || !word.All(c => c is >= 'a' and <= 'z')) return null;
        int limit = word.Length >= 7 ? 2 : 1;
        return _englishWords
            .Select(w => (Word: w.Key, Uses: w.Value, Distance: Math.Abs(w.Key.Length - word.Length) > limit ? limit + 1 : EditDistance(w.Key, word, limit)))
            .Where(w => w.Distance <= limit)
            .OrderBy(w => w.Distance).ThenByDescending(w => w.Uses)
            .Select(w => w.Word)
            .FirstOrDefault();
    }

    // Letters added, dropped, changed or two swapped (optimal string alignment), stopping above the limit.
    private static int EditDistance(string a, string b, int limit)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
        {
            int rowBest = int.MaxValue;
            for (int j = 1; j <= b.Length; j++)
            {
                int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                int v = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, d[i - 2, j - 2] + 1);
                d[i, j] = v;
                rowBest = Math.Min(rowBest, v);
            }
            if (rowBest > limit) return limit + 1;
        }
        return d[a.Length, b.Length];
    }

    /// <summary>
    /// Words matching <paramref name="query"/>, best first. Urdu script is looked up as an Urdu word (or a form of
    /// one); other text both as Roman Urdu and as English, with exact matches of either before partial ones.
    /// </summary>
    public IReadOnlyList<DictionaryMatch> Search(string query, int max = 30)
    {
        query = query.Trim();
        if (query.Length == 0) return [];
        var results = new List<DictionaryMatch>();
        var seen = new HashSet<int>();

        void Take(IEnumerable<int> indexes, DictionaryMatchKind kind, string? form = null)
        {
            foreach (int i in indexes)
                if (results.Count < max && seen.Add(i)) results.Add(new DictionaryMatch(_entries[i], kind, form));
        }

        if (IsUrduScript(query))
        {
            string key = UrduKey(query);
            List<int> exact = _byUrdu.TryGetValue(key, out var found) ? found : [];
            // The word itself, then the words it is a form of, before places and people of that name:
            // "گیا" is first a form of جانا, then the city Gaya.
            Take(exact.Where(i => !_isName[i]).OrderByDescending(i => _entries[i].Commonness), DictionaryMatchKind.Urdu);
            if (_forms.TryGetValue(key, out var lemmas))
                Take(lemmas.OrderByDescending(i => _entries[i].Commonness), DictionaryMatchKind.Urdu, query);
            Take(exact, DictionaryMatchKind.Urdu);
            Take(StartingWith(_urduKeys, key), DictionaryMatchKind.Urdu);
            return results;
        }

        string roman = RomanKey(query);
        var english = SearchEnglish(query);
        var englishExact = english.Where(e => e.Score < 100).Select(e => e.Index).ToList();
        _byRoman.TryGetValue(roman, out var romanExact);
        // "bat" is both Urdu بات and English; "tree" only reads as Urdu ("tri") once respelled, so English comes first.
        bool typedAsRoman = roman == Regex.Replace(query.ToLowerInvariant(), @"\s+", " ");
        var romanBest = romanExact?.OrderByDescending(i => _entries[i].Commonness).ToList();
        if (romanBest is not null && (typedAsRoman || englishExact.Count == 0)) Take(romanBest, DictionaryMatchKind.Roman);
        Take(englishExact, DictionaryMatchKind.English);
        if (romanBest is not null) Take(romanBest, DictionaryMatchKind.Roman);
        // Near spellings only help Roman Urdu; for an English word they would list unrelated Urdu words.
        if (roman.Length >= 3 && (romanExact is not null || englishExact.Count == 0))
            Take(StartingWith(_romanKeys, roman), DictionaryMatchKind.Roman);
        if (roman.Length >= 3 && romanExact is null && englishExact.Count == 0)
            Take(OneEditAway(roman), DictionaryMatchKind.Roman);
        Take(english.Select(e => e.Index), DictionaryMatchKind.English);
        return results;
    }

    // Words whose key starts with the query's: common ones first, then the shortest (closest to what was typed).
    private IEnumerable<int> StartingWith(string[] keys, string key) =>
        Enumerable.Range(0, keys.Length)
            .Where(i => keys[i].Length > key.Length && keys[i].StartsWith(key, StringComparison.Ordinal))
            .OrderBy(i => _isName[i])
            .ThenByDescending(i => Math.Round(_entries[i].Commonness / 3))
            .ThenBy(i => keys[i].Length).ThenBy(i => keys[i], StringComparer.Ordinal);

    // Roman spellings one letter added, dropped or changed away ("kia" for "kya").
    private IEnumerable<int> OneEditAway(string key) =>
        Enumerable.Range(0, _romanKeys.Length)
            .Where(i => _romanKeys[i].Length > 0 && Math.Abs(_romanKeys[i].Length - key.Length) <= 1 &&
                        _romanKeys[i] != key && WithinOneEdit(_romanKeys[i], key))
            .OrderBy(i => _isName[i])
            .ThenBy(i => Math.Abs(_romanKeys[i].Length - key.Length))   // a changed letter first: "kia", "kya"
            .ThenByDescending(i => _entries[i].Commonness)
            .ThenBy(i => _romanKeys[i].Length);

    /// <summary>
    /// Entries with the English words of <paramref name="query"/> in their meanings, best first. Score: under 100
    /// when one meaning is exactly the query ("water", or "to go" for "go"), places and people after ordinary
    /// words. Then by <see cref="Rank"/>: how common the Urdu word is and how early that meaning comes, so
    /// "simple" gives سادہ ("plain, simple") before چھٹا, whose meanings start with "untethered".
    /// </summary>
    private List<(int Index, int Score)> SearchEnglish(string query)
    {
        string q = EnglishKey(query);
        if (q.Length < 2) return [];
        var word = EnglishPattern(query);
        var found = new List<(int Index, int Score, double Rank)>();
        for (int i = 0; i < _entries.Length; i++)
        {
            int best = int.MaxValue, order = 0;
            double place = 0;
            foreach (var sense in _entries[i].Senses)
                foreach (string gloss in sense.Glosses)
                {
                    if (word.IsMatch(gloss))
                    {
                        // Each meaning lists close words: "house, home"; "to go, to leave". The first is the main one.
                        var parts = gloss.Split([',', ';'], StringSplitOptions.TrimEntries);
                        int part = Array.FindIndex(parts, p => EnglishKey(p) == q);
                        int score = (part >= 0 ? 0 : 200) + (_isName[i] ? 60 : 0);
                        if (score < best) (best, place) = (score, order + 0.5 * Math.Max(part, 0));
                    }
                    order++;
                }
            if (best != int.MaxValue) found.Add((i, best, Rank(i, place)));
        }
        return found.OrderBy(f => f.Score).ThenBy(f => f.Rank).ThenBy(f => _entries[f.Index].Urdu.Length)
            .Select(f => (f.Index, f.Score)).ToList();
    }

    // Lower is better: a common word (see DictionaryEntry.Commonness: پانی -7.8, نیر -19.4) whose matching meaning
    // comes early. One step later in the meanings weighs as much as 4 points less common.
    private double Rank(int index, double place) => 2 * place - 0.5 * _entries[index].Commonness;

    /// <summary>
    /// The English word or words of a query as whole words (case does not matter), to find them in meanings:
    /// "go" in "to go, to leave" but not in "good".
    /// </summary>
    public static Regex EnglishPattern(string query) =>
        new(@"(?<![\p{L}\p{N}])" + Regex.Escape(EnglishKey(query)) + @"(?![\p{L}\p{N}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static string EnglishKey(string text)
    {
        string s = Regex.Replace(text.ToLowerInvariant(), @"\([^)]*\)", " ");
        s = Regex.Replace(s, @"^\s*(to|a|an|the)\s+", "");
        return Regex.Replace(s, @"[^\p{L}\p{N}' -]", " ").Trim();
    }

    /// <summary>Whether the text is written in Urdu (Arabic) script.</summary>
    public static bool IsUrduScript(string text) => text.Any(c => c is >= '؀' and <= 'ۿ' or >= 'ݐ' and <= 'ݿ');

    /// <summary>
    /// An Urdu word for comparing: no vowel marks or tatweel, and the Arabic forms of yeh, kaf and heh as the Urdu
    /// ones, since keyboards and Whisper write both.
    /// </summary>
    public static string UrduKey(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (char c in text.Normalize(NormalizationForm.FormC))
        {
            if (c is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ' or '‌' or '‍' or '‏') continue;
            sb.Append(c switch
            {
                'ي' or 'ى' => 'ی',   // ي ى -> ی
                'ك' => 'ک',               // ك -> ک
                'ه' => 'ہ',               // ه -> ہ
                'ۂ' => 'ہ',               // ۂ -> ہ
                'ۓ' => 'ے',               // ۓ -> ے
                'أ' or 'إ' => 'ا',   // أ إ -> ا
                _ => c,
            });
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    /// <summary>
    /// A romanization for comparing: plain letters, as people type Roman Urdu. Wiktionary's "bāp", "cirāġ" and
    /// "śams" become "bap", "chiragh" and "shams", like the typed "baap", "chiragh" and "shams"; doubled letters
    /// count once, "ee" is "i", "oo" is "u", "w" is "v" and "q" is "k".
    /// </summary>
    public static string RomanKey(string text)
    {
        var sb = new StringBuilder(text.Length + 4);
        string lower = text.ToLowerInvariant().Normalize(NormalizationForm.FormC);
        for (int i = 0; i < lower.Length; i++)
        {
            char c = lower[i];
            char next = i + 1 < lower.Length ? lower[i + 1] : '\0';
            switch (c)
            {
                case 'ś' or 'š' or 'ṣ': sb.Append("sh"); break;
                case 'č' or 'ć': sb.Append("ch"); break;
                case 'c': sb.Append(next == 'h' ? "c" : "ch"); break;   // Wiktionary's "c" is ch, its "ch" chh
                case 'ġ' or 'ğ' or 'ḡ': sb.Append("gh"); break;
                case 'ḵ' or 'x': sb.Append("kh"); break;
                case 'ž' or 'ź': sb.Append("zh"); break;
                case 'q': sb.Append('k'); break;
                case 'w': sb.Append('v'); break;
                default: sb.Append(c); break;
            }
        }
        // Drop accents (ā, ṭ, õ, nasal marks), apostrophes and hyphens.
        var plain = new StringBuilder(sb.Length);
        foreach (char c in sb.ToString().Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (c is >= 'a' and <= 'z' or ' ') plain.Append(c);
        }
        string s = plain.ToString().Replace("ee", "i").Replace("oo", "u");
        var key = new StringBuilder(s.Length);
        foreach (char c in s)
            if (key.Length == 0 || key[^1] != c) key.Append(c);
        return Regex.Replace(key.ToString(), @"\s+", " ").Trim();
    }

    private static bool WithinOneEdit(string a, string b)
    {
        if (a.Length < b.Length) (a, b) = (b, a);
        int i = 0, j = 0, edits = 0;
        while (i < a.Length && j < b.Length)
        {
            if (a[i] == b[j]) { i++; j++; continue; }
            if (++edits > 1) return false;
            if (a.Length == b.Length) { i++; j++; } else i++;
        }
        return edits + (a.Length - i) <= 1;
    }
}
