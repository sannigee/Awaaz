using Awaaz.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace Awaaz.Translation;

/// <summary>
/// Urdu speech with Meta's MMS voice (VITS) exported to ONNX for sherpa-onnx: each letter of the text is one
/// token, with the blank token 0 between letters as the model was trained, and the model writes the sound
/// directly (16 kHz).
/// </summary>
public sealed class MmsVoice : IUrduSynthesizer
{
    // The settings MMS was published with: how varied the voice and the length of each sound are.
    private const float NoiseScale = 0.667f, NoiseScaleDuration = 0.8f;

    private readonly InferenceSession _session;
    private readonly Dictionary<char, long> _tokens = [];

    public int SampleRate { get; }

    /// <summary>Speed: 1 is the model's own; above 1 is slower. Words are said a little slowly to be heard clearly.</summary>
    public float LengthScale { get; init; } = 1.1f;

    public MmsVoice(string directory, int threads)
    {
        using (var options = new SessionOptions { IntraOpNumThreads = threads, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL })
            _session = new InferenceSession(Path.Combine(directory, VoiceModel.ModelFile), options);

        // "<letter> <id>" per line; the space is a letter too ("  26").
        foreach (string line in File.ReadAllLines(Path.Combine(directory, VoiceModel.TokensFile)))
        {
            int split = line.LastIndexOf(' ');
            if (split != 1 || !long.TryParse(line[(split + 1)..], out long id)) continue;
            _tokens[line[0]] = id;
        }
        SampleRate = _session.ModelMetadata.CustomMetadataMap.TryGetValue("sample_rate", out var rate) && int.TryParse(rate, out int r) ? r : 16000;
    }

    // A word said on its own loses its first sound (کتاب comes out as "تاب"), so it is said inside this short
    // sentence, "یہ لفظ … ہے" ("the word is …"), and cut out of it; Whisper heard words right far more often so.
    private const string Before = "یہ لفظ ", After = " ہے";

    public float[] Synthesize(string text, CancellationToken cancellationToken = default)
    {
        var word = Ids(Letters(text));
        long space = _tokens.GetValueOrDefault(' ', -1);
        while (word.Count > 0 && word[^1] == space) word.RemoveAt(word.Count - 1);   // "پانی۔"
        if (word.Count == 0) return [];
        cancellationToken.ThrowIfCancellationRequested();
        if (word.Contains(space)) return Run(word).Samples;

        var before = Ids(Before);
        var (samples, frames) = Run([.. before, .. word, .. Ids(After)]);
        int hop = (int)Math.Round(samples.Length / frames.Sum());   // samples per frame (256)
        // Tokens are blank, letter, blank, letter, …: from the space before the word to the blank after its last letter.
        int first = 2 * before.Count - 1, last = 2 * (before.Count + word.Count);
        int start = (int)frames.Take(first).Sum() * hop;
        int end = Math.Min(samples.Length, (int)frames.Take(last + 1).Sum() * hop);
        return FadeEnds(samples[start..end]);
    }

    private List<long> Ids(IEnumerable<char> letters) => letters.Where(_tokens.ContainsKey).Select(c => _tokens[c]).ToList();

    // The sound and how many frames each token took.
    private (float[] Samples, float[] Frames) Run(List<long> letters)
    {
        // Blank, letter, blank, letter, ..., blank.
        var ids = new long[letters.Count * 2 + 1];
        for (int i = 0; i < letters.Count; i++) ids[2 * i + 1] = letters[i];

        using var results = _session.Run(
        [
            NamedOnnxValue.CreateFromTensor("x", new DenseTensor<long>(ids, [1, ids.Length])),
            NamedOnnxValue.CreateFromTensor("x_length", new DenseTensor<long>(new[] { (long)ids.Length }, [1])),
            NamedOnnxValue.CreateFromTensor("noise_scale", new DenseTensor<float>(new[] { NoiseScale }, [1])),
            NamedOnnxValue.CreateFromTensor("length_scale", new DenseTensor<float>(new[] { LengthScale }, [1])),
            NamedOnnxValue.CreateFromTensor("noise_scale_w", new DenseTensor<float>(new[] { NoiseScaleDuration }, [1])),
        ]);
        return (results.First(r => r.Name == "y").AsTensor<float>().ToArray(),
                results.First(r => r.Name == "durations").AsTensor<float>().ToArray());
    }

    // 10 ms fades, so a cut does not click.
    private float[] FadeEnds(float[] samples)
    {
        int fade = Math.Min(SampleRate / 100, samples.Length / 2);
        for (int i = 0; i < fade; i++)
        {
            float gain = (float)i / fade;
            samples[i] *= gain;
            samples[^(i + 1)] *= gain;
        }
        return samples;
    }

    // The text in the letters the voice knows: one form of each letter (ي → ی, ك → ک, ه → ہ), Urdu digits as
    // digits, punctuation as a space; vowel marks other than khari zabar are not in its alphabet and fall away.
    private static IEnumerable<char> Letters(string text)
    {
        bool space = true;
        foreach (char c in text.Normalize(System.Text.NormalizationForm.FormC))
        {
            string mapped = c switch
            {
                'ي' or 'ى' => "ی",
                'ك' => "ک",
                'ه' or 'ة' or 'ۃ' => "ہ",
                'ۓ' => "ئے",
                'إ' or 'ٱ' => "ا",
                >= '۰' and <= '۹' => ((char)('0' + (c - '۰'))).ToString(),
                >= '٠' and <= '٩' => ((char)('0' + (c - '٠'))).ToString(),
                _ when char.IsWhiteSpace(c) || char.IsPunctuation(c) || c is '۔' or '،' or '؟' or '؛' => " ",
                _ => c.ToString(),
            };
            foreach (char m in mapped)
            {
                // One space between words, none at the start.
                if (m == ' ')
                {
                    if (!space) yield return ' ';
                    space = true;
                    continue;
                }
                space = false;
                yield return m;
            }
        }
    }

    public void Dispose() => _session.Dispose();
}
