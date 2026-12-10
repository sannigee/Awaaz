using System.Text;

/// <summary>
/// How common an Urdu word is, from a SentencePiece unigram model trained on Urdu text (OPUS-MT's source.spm,
/// which Awaaz already uses for offline translation): the log probability of the word's best split into pieces.
/// Everyday words are single pieces or a few likely ones ("سادہ" -9); rare ones need many unlikely pieces.
/// Wiktionary says nothing about how common a word is, so without this "simple" listed rare words first.
/// </summary>
sealed class Commonness
{
    private const float Unknown = -20f;   // a character the model does not have
    private readonly Dictionary<string, float> _pieces = new(StringComparer.Ordinal);
    private readonly int _longest;

    public Commonness(string spmPath)
    {
        var data = File.ReadAllBytes(spmPath);
        int at = 0;
        while (at < data.Length)
        {
            var (field, wire) = Tag(data, ref at);
            if (field == 1 && wire == 2)
            {
                int length = (int)Varint(data, ref at);
                ReadPiece(data, at, at + length);
                at += length;
            }
            else Skip(data, ref at, wire);
        }
        _longest = _pieces.Keys.Max(p => p.Length);
    }

    /// <summary>Log probability of the word (higher is more common), rounded to one decimal.</summary>
    public double Of(string word)
    {
        string text = "▁" + word.Replace(' ', '▁');
        var best = new float[text.Length + 1];
        Array.Fill(best, float.NegativeInfinity);
        best[0] = 0;
        for (int end = 1; end <= text.Length; end++)
            for (int start = Math.Max(0, end - _longest); start < end; start++)
            {
                if (float.IsNegativeInfinity(best[start])) continue;
                float score = _pieces.TryGetValue(text[start..end], out float s) ? s
                    : end - start == 1 ? Unknown : float.NegativeInfinity;
                if (best[start] + score > best[end]) best[end] = best[start] + score;
            }
        return Math.Round(best[text.Length], 1);
    }

    private void ReadPiece(byte[] data, int at, int end)
    {
        string? piece = null;
        float score = 0;
        int type = 1;
        while (at < end)
        {
            var (field, wire) = Tag(data, ref at);
            if (field == 1 && wire == 2)
            {
                int length = (int)Varint(data, ref at);
                piece = Encoding.UTF8.GetString(data, at, length);
                at += length;
            }
            else if (field == 2 && wire == 5)
            {
                score = BitConverter.ToSingle(data, at);
                at += 4;
            }
            else if (field == 3 && wire == 0) type = (int)Varint(data, ref at);
            else Skip(data, ref at, wire);
        }
        // Only ordinary pieces: not <unk>, <s>, </s> or byte fallbacks.
        if (piece is not null && type is 1 or 4) _pieces.TryAdd(piece, score);
    }

    private static (int Field, int Wire) Tag(byte[] data, ref int at)
    {
        ulong tag = Varint(data, ref at);
        return ((int)(tag >> 3), (int)(tag & 7));
    }

    private static ulong Varint(byte[] data, ref int at)
    {
        ulong value = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte b = data[at++];
            value |= (ulong)(b & 0x7F) << shift;
            if (b < 0x80) return value;
        }
    }

    private static void Skip(byte[] data, ref int at, int wire)
    {
        switch (wire)
        {
            case 0: Varint(data, ref at); break;
            case 1: at += 8; break;
            case 2:
                // Read first: "at += Varint(ref at)" would add to the position before the length's own bytes.
                int length = (int)Varint(data, ref at);
                at += length;
                break;
            case 5: at += 4; break;
            default: throw new InvalidDataException($"Unexpected protobuf wire type {wire} at byte {at}.");
        }
    }
}
