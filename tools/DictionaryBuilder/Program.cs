// Builds Awaaz's offline Urdu-English word list (src/Awaaz.Core/Data/ur-en.json.gz) from the kaikki.org
// extract of English Wiktionary's Urdu entries (CC BY-SA 4.0 and GFDL, like Wiktionary itself):
//
//   curl -O https://kaikki.org/dictionary/Urdu/kaikki.org-dictionary-Urdu.jsonl.gz
//   dotnet run --project tools/DictionaryBuilder -- kaikki.org-dictionary-Urdu.jsonl.gz src/Awaaz.Core/Data/ur-en.json.gz \
//       %LOCALAPPDATA%\Awaaz\models\opus-mt-ur-en\source.spm
//
// Keeps, per Urdu word: its romanization, for each part of speech the English glosses, and how common it is
// (see Commonness; from the offline translation model's source.spm, which the app downloads). Inflected forms
// (declension and conjugation tables, and entries that are only "plural of …" and the like) point to their word.
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length != 3)
{
    Console.Error.WriteLine("usage: DictionaryBuilder <kaikki Urdu .jsonl or .jsonl.gz> <output .json.gz> <opus-mt-ur-en source.spm>");
    return 1;
}
var commonness = new Commonness(args[2]);

var words = new List<Word>();
var byWord = new Dictionary<string, Word>();
var forms = new Dictionary<string, List<string>>();    // inflected form -> its words ("کیا": کرنا…)
var formOf = new List<(string Form, string Word)>();   // entries that are only a form of another word

using (var input = OpenText(args[0]))
{
    string? line;
    while ((line = input.ReadLine()) is not null)
    {
        var e = JsonNode.Parse(line)!.AsObject();
        if ((string?)e["lang_code"] != "ur") continue;
        string word = Clean((string)e["word"]!);
        if (word.Length == 0) continue;
        string pos = (string?)e["pos"] ?? "";

        var glosses = new List<string>();
        foreach (var sense in e["senses"]?.AsArray() ?? [])
        {
            if (sense?["glosses"] is not JsonArray g || g.Count == 0) continue;
            if (sense["form_of"] is JsonArray of && of.Count > 0)
            {
                if ((string?)of[0]?["word"] is { Length: > 0 } lemma && Clean(lemma) != word) formOf.Add((word, Clean(lemma)));
                continue;
            }
            // Sub-senses repeat their parent's gloss first; the last one is the specific meaning.
            string gloss = ((string?)g[^1] ?? "").Trim();
            if (gloss.Length > 0 && !glosses.Contains(gloss)) glosses.Add(gloss);
        }

        string? roman = null;
        foreach (var f in e["forms"]?.AsArray() ?? [])
        {
            var tags = f?["tags"]?.AsArray().Select(t => (string?)t).ToList() ?? [];
            string form = Clean((string?)f?["form"] ?? "");
            if (tags.Contains("romanization")) roman ??= ((string?)f!["form"])?.Trim();
            else if (f?["source"] is not null && form.Length > 0 && form != word && IsUrdu(form)) AddForm(form, word);
        }

        if (glosses.Count == 0) continue;
        if (!byWord.TryGetValue(word, out var w))
        {
            w = new Word(word, roman, []);
            byWord[word] = w;
            words.Add(w);
        }
        w.Roman ??= roman;
        var same = w.Senses.FirstOrDefault(s => s.Pos == pos);
        if (same is null) w.Senses.Add(new Sense(pos, glosses));
        else same.Glosses.AddRange(glosses.Where(g => !same.Glosses.Contains(g)));
    }
}

foreach (var (form, lemma) in formOf) AddForm(form, lemma);
// Only the words that made it in. A form can be a word itself too ("گیا": the city Gaya, and a form of جانا).
var keptForms = forms
    .Select(f => (f.Key, Words: f.Value.Where(byWord.ContainsKey).ToList()))
    .Where(f => f.Words.Count > 0)
    .OrderBy(f => f.Key, StringComparer.Ordinal)
    .ToDictionary(f => f.Key, f => f.Words);

var output = new JsonObject
{
    ["source"] = "English Wiktionary (Urdu entries), extracted by kaikki.org (wiktextract)",
    ["license"] = "CC BY-SA 4.0 and GFDL; https://en.wiktionary.org",
    ["words"] = new JsonArray(words.Select(w => (JsonNode)new JsonObject
    {
        ["w"] = w.Text,
        ["r"] = w.Roman,
        ["f"] = commonness.Of(w.Text),
        ["s"] = new JsonArray(w.Senses.Select(s => (JsonNode)new JsonObject
        {
            ["p"] = s.Pos,
            ["g"] = new JsonArray(s.Glosses.Select(g => (JsonNode)JsonValue.Create(g)!).ToArray()),
        }).ToArray()),
    }).ToArray()),
    // One word as a string, several as an array.
    ["forms"] = new JsonObject(keptForms.Select(f => KeyValuePair.Create(f.Key, f.Value.Count == 1
        ? (JsonNode?)JsonValue.Create(f.Value[0])
        : new JsonArray(f.Value.Select(w => (JsonNode)JsonValue.Create(w)!).ToArray())))),
};

var json = output.ToJsonString(new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
using (var file = File.Create(args[1]))
using (var gz = new GZipStream(file, CompressionLevel.SmallestSize))
using (var writer = new StreamWriter(gz, new System.Text.UTF8Encoding(false)))
    writer.Write(json);

Console.WriteLine($"{words.Count} words, {words.Sum(w => w.Senses.Count)} parts of speech, {keptForms.Count} inflected forms; " +
                  $"{json.Length / 1024} KB of JSON, {new FileInfo(args[1]).Length / 1024} KB written to {args[1]}");
return 0;

void AddForm(string form, string word)
{
    if (form == word) return;
    if (!forms.TryGetValue(form, out var list)) forms[form] = list = [];
    if (!list.Contains(word)) list.Add(word);
}

static StreamReader OpenText(string path)
{
    Stream s = File.OpenRead(path);
    if (path.EndsWith(".gz", StringComparison.OrdinalIgnoreCase)) s = new GZipStream(s, CompressionMode.Decompress);
    return new StreamReader(s);
}

// Headwords as they are written, without the vowel marks some carry ("کْیا" is "کیا").
static string Clean(string text) =>
    new string(text.Where(c => !(c is >= 'ً' and <= 'ٟ' || c is 'ٰ' or 'ـ' or '‌' or '‍')).ToArray()).Trim();

static bool IsUrdu(string text) => text.Any(c => c is >= '؀' and <= 'ۿ');

sealed class Word(string text, string? roman, List<Sense> senses)
{
    public string Text { get; } = text;
    public string? Roman { get; set; } = roman;
    public List<Sense> Senses { get; } = senses;
}

sealed record Sense(string Pos, List<string> Glosses);
