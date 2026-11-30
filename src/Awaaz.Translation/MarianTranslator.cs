using System.Text.Json;
using Awaaz.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using Microsoft.ML.Tokenizers;

namespace Awaaz.Translation;

/// <summary>
/// Offline translation with a Marian (OPUS-MT) model exported to ONNX for Transformers.js: the text is cut
/// into SentencePiece pieces, mapped to the model's vocabulary, encoded once, and then written word piece by
/// word piece with beam search over the decoder and its key/value cache.
/// </summary>
/// <remarks>Checked against the PyTorch model: "یہ ایک کتاب ہے۔" gives "It's a Book." in both.</remarks>
public sealed class MarianTranslator : ITranslator
{
    // opus-mt models: 6 encoder and 6 decoder layers, 8 attention heads of 64.
    private const int Layers = 6, Heads = 8, HeadSize = 64;
    private const int MaxTokens = 512;

    private readonly InferenceSession _encoder;
    private readonly InferenceSession _decoder;
    private readonly SentencePieceTokenizer _pieces;
    private readonly Dictionary<string, int> _vocabulary;
    private readonly string[] _tokens;
    private readonly int _end, _unknown, _padding;

    /// <summary>Candidate sentences weighed at each step; 1 is greedy. 4 gave slightly better English for ~1.5x the time.</summary>
    public int BeamSize { get; init; } = 4;

    public MarianTranslator(string directory, int threads)
    {
        using (var options = new SessionOptions { IntraOpNumThreads = threads, GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL })
        {
            _encoder = new InferenceSession(Path.Combine(directory, TranslationModel.EncoderFile), options);
            _decoder = new InferenceSession(Path.Combine(directory, TranslationModel.DecoderFile), options);
        }
        using (var spm = File.OpenRead(Path.Combine(directory, TranslationModel.SourcePiecesFile)))
            _pieces = SentencePieceTokenizer.Create(spm, false, false);
        _vocabulary = JsonSerializer.Deserialize<Dictionary<string, int>>(
                          File.ReadAllText(Path.Combine(directory, TranslationModel.VocabularyFile)))
                      ?? throw new InvalidDataException("The translation vocabulary is empty.");
        _tokens = new string[_vocabulary.Values.Max() + 1];
        foreach (var (piece, id) in _vocabulary) _tokens[id] = piece;
        _end = _vocabulary["</s>"];
        _unknown = _vocabulary["<unk>"];
        _padding = _vocabulary["<pad>"];
    }

    public string Translate(string sentence, CancellationToken cancellationToken = default)
    {
        var ids = _pieces.EncodeToTokens(sentence, out _)
            .Select(t => _vocabulary.TryGetValue(t.Value, out int id) ? id : _unknown)
            .Take(MaxTokens - 1)
            .Append(_end)
            .Select(id => (long)id)
            .ToArray();
        if (ids.Length == 1) return string.Empty;

        int length = ids.Length;
        float[] encoded;
        using (var results = _encoder.Run(
        [
            NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(ids, [1, length])),
            NamedOnnxValue.CreateFromTensor("attention_mask", new DenseTensor<long>(Ones(length), [1, length])),
        ]))
        {
            encoded = results.First(r => r.Name == "last_hidden_state").AsTensor<float>().ToArray();
        }

        // English is rarely more than three pieces per Urdu piece; the cap stops a repetition loop early.
        return Detokenize(BeamSearch(encoded, length, Math.Min(MaxTokens, length * 3 + 10), cancellationToken));
    }

    private sealed record Beam(List<int> Tokens, double Score);

    private List<int> BeamSearch(float[] encoded, int sourceLength, int maxLength, CancellationToken cancellationToken)
    {
        var beams = new List<Beam> { new([], 0) };
        var finished = new List<(List<int> Tokens, double Score)>();
        float[][]? decoderCache = null;   // per layer key, value: [beams, heads, steps so far, 64]
        float[][]? encoderCache = null;   // per layer key, value: [beams, heads, source length, 64]

        for (int step = 0; step < maxLength; step++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int batch = beams.Count;

            // The first step starts from the padding token (Marian's start token) and computes the cache.
            var inputs = new List<NamedOnnxValue>
            {
                NamedOnnxValue.CreateFromTensor("input_ids", new DenseTensor<long>(
                    beams.Select(b => (long)(b.Tokens.Count == 0 ? _padding : b.Tokens[^1])).ToArray(), [batch, 1])),
                NamedOnnxValue.CreateFromTensor("encoder_attention_mask", new DenseTensor<long>(Ones(batch * sourceLength), [batch, sourceLength])),
                NamedOnnxValue.CreateFromTensor("encoder_hidden_states", new DenseTensor<float>(Repeat(encoded, batch), [batch, sourceLength, Heads * HeadSize])),
                NamedOnnxValue.CreateFromTensor("use_cache_branch", new DenseTensor<bool>(new[] { step > 0 }, [1])),
            };
            for (int layer = 0; layer < Layers; layer++)
            {
                AddCache(inputs, $"past_key_values.{layer}.decoder", decoderCache, layer, [batch, Heads, step, HeadSize]);
                AddCache(inputs, $"past_key_values.{layer}.encoder", encoderCache, layer, [batch, Heads, step == 0 ? 0 : sourceLength, HeadSize]);
            }

            float[] logits;
            var nextDecoderCache = new float[Layers * 2][];
            using (var results = _decoder.Run(inputs))
            {
                var output = results.ToDictionary(r => r.Name);
                logits = output["logits"].AsTensor<float>().ToArray();
                for (int layer = 0; layer < Layers; layer++)
                {
                    nextDecoderCache[layer * 2] = output[$"present.{layer}.decoder.key"].AsTensor<float>().ToArray();
                    nextDecoderCache[layer * 2 + 1] = output[$"present.{layer}.decoder.value"].AsTensor<float>().ToArray();
                }
                // The encoder part of the cache is the same at every step, so it is only taken from the first.
                if (step == 0)
                {
                    encoderCache = new float[Layers * 2][];
                    for (int layer = 0; layer < Layers; layer++)
                    {
                        encoderCache[layer * 2] = output[$"present.{layer}.encoder.key"].AsTensor<float>().ToArray();
                        encoderCache[layer * 2 + 1] = output[$"present.{layer}.encoder.value"].AsTensor<float>().ToArray();
                    }
                }
            }

            // The best continuations of all beams together.
            int vocabulary = logits.Length / batch;
            var candidates = new List<(int Beam, int Token, double Score)>();
            for (int b = 0; b < batch; b++)
            {
                var row = logits.AsSpan(b * vocabulary, vocabulary);
                row[_padding] = float.NegativeInfinity;
                double logSum = LogSumExp(row);
                foreach (int token in TopK(row, BeamSize * 2))
                    candidates.Add((b, token, beams[b].Score + row[token] - logSum));
            }
            candidates.Sort((x, y) => y.Score.CompareTo(x.Score));

            var next = new List<Beam>();
            var origins = new List<int>();
            foreach (var (b, token, score) in candidates)
            {
                if (token == _end)
                {
                    // Longer sentences have lower totals; dividing by the length compares them fairly.
                    finished.Add((beams[b].Tokens, score / (beams[b].Tokens.Count + 1)));
                    continue;
                }
                next.Add(new Beam([.. beams[b].Tokens, token], score));
                origins.Add(b);
                if (next.Count == BeamSize) break;
            }

            // Done when enough sentences are finished and no running one can still beat them.
            if (next.Count == 0) break;
            if (finished.Count >= BeamSize)
            {
                double worst = finished.Select(f => f.Score).OrderDescending().Take(BeamSize).Min();
                if (next[0].Score / (step + 2) < worst) break;
            }

            beams = next;
            decoderCache = nextDecoderCache.Select(c => Gather(c, origins, batch)).ToArray();
            // Every beam has the same encoder cache; only the number of beams can change.
            if (origins.Count != batch) encoderCache = encoderCache!.Select(c => Gather(c, origins, batch)).ToArray();
        }

        return finished.Count > 0 ? finished.MaxBy(f => f.Score).Tokens : beams[0].Tokens;
    }

    private static void AddCache(List<NamedOnnxValue> inputs, string name, float[][]? cache, int layer, int[] shape)
    {
        inputs.Add(NamedOnnxValue.CreateFromTensor(name + ".key", new DenseTensor<float>(cache?[layer * 2] ?? [], shape)));
        inputs.Add(NamedOnnxValue.CreateFromTensor(name + ".value", new DenseTensor<float>(cache?[layer * 2 + 1] ?? [], shape)));
    }

    private string Detokenize(List<int> ids)
    {
        string text = string.Concat(ids.Where(id => id != _end && id != _padding && id != _unknown).Select(id => _tokens[id]))
            .Replace('▁', ' ')
            .Trim();
        // As transformers' clean_up_tokenization_spaces, which the model's reference output uses.
        foreach (var (from, to) in Cleanup) text = text.Replace(from, to);
        return text;
    }

    private static readonly (string From, string To)[] Cleanup =
        [(" .", "."), (" ?", "?"), (" !", "!"), (" ,", ","), (" ' ", "'"), (" n't", "n't"), (" 'm", "'m"), (" 's", "'s"), (" 've", "'ve"), (" 're", "'re")];

    private static long[] Ones(int count) => Enumerable.Repeat(1L, count).ToArray();

    private static float[] Repeat(float[] data, int times)
    {
        if (times == 1) return data;
        var all = new float[data.Length * times];
        for (int i = 0; i < times; i++) data.CopyTo(all, i * data.Length);
        return all;
    }

    // The rows of a [batch, ...] tensor in the given order (the beams that continue; one may continue twice).
    private static float[] Gather(float[] data, List<int> rows, int batch)
    {
        int size = data.Length / batch;
        var result = new float[size * rows.Count];
        for (int i = 0; i < rows.Count; i++) Array.Copy(data, rows[i] * size, result, i * size, size);
        return result;
    }

    private static double LogSumExp(Span<float> values)
    {
        float max = float.NegativeInfinity;
        foreach (float v in values) if (v > max) max = v;
        double sum = 0;
        foreach (float v in values) sum += Math.Exp(v - max);
        return max + Math.Log(sum);
    }

    // Indexes of the k largest values, largest first.
    private static int[] TopK(Span<float> values, int k)
    {
        var best = new List<int>(k + 1);
        for (int i = 0; i < values.Length; i++)
        {
            if (best.Count == k && values[i] <= values[best[^1]]) continue;
            int at = best.Count;
            while (at > 0 && values[best[at - 1]] < values[i]) at--;
            best.Insert(at, i);
            if (best.Count > k) best.RemoveAt(k);
        }
        return [.. best];
    }

    public void Dispose()
    {
        _encoder.Dispose();
        _decoder.Dispose();
    }
}
