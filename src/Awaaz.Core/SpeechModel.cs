namespace Awaaz.Core;

/// <summary>A Whisper model in ggml format.</summary>
/// <param name="SourceUrl">Where to download it; null when it has to be installed by hand.</param>
/// <param name="KeepsUp">
/// Fast enough to write each sentence before the next one ends, so no live draft is needed.
/// </param>
public sealed record SpeechModel(
    string Key, string FileName, string DisplayName, int SizeMb, string Description, string? SourceUrl, bool KeepsUp)
{
    private const string WhisperCppModels = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

    /// <summary>Awaaz's own Urdu models, converted and quantized for whisper.cpp (public Hugging Face repo).</summary>
    public const string AwaazModels = "https://huggingface.co/MSohailNawaz/awaaz-urdu-whisper/resolve/main/";

    public bool CanDownload => SourceUrl is not null;

    /// <summary>Trained only on Urdu; other languages come out wrong.</summary>
    public bool UrduOnly { get; init; }

    /// <summary>
    /// whisper-small fine-tuned on Urdu (khawajaaliarshad/whisper-small-urdu, Apache-2.0), converted to
    /// ggml and quantized to q8_0 (same text as f16 in testing, half the size). Ran about 3x faster than
    /// speech on CPU alone.
    /// </summary>
    public static readonly SpeechModel UrduFast = new(
        "urdu-small", "ggml-small-urdu-q8_0.bin", "Urdu fast (small, trained on Urdu)", 252,
        "Light: about 300 MB of memory, runs on any computer and writes Urdu as you speak. Urdu only.", AwaazModels + "ggml-small-urdu-q8_0.bin", KeepsUp: true)
    {
        UrduOnly = true,
    };

    /// <summary>
    /// large-v3-turbo with the awaaz-se-alfaaz/whisper-turbo-v3-urdu LoRA adapter merged in (Apache-2.0),
    /// converted to ggml and quantized to q8_0. Fewest mistakes on the user's Urdu recordings of all
    /// models tried, but slower than speech on weak hardware, so it is paired with a live draft.
    /// </summary>
    public static readonly SpeechModel UrduAccurate = new(
        "urdu-turbo", "ggml-turbo-urdu-awaaz-q8_0.bin", "Urdu accurate (turbo, trained on Urdu)", 834,
        "Fewest mistakes in Urdu, but heavy: about 1.5 GB of memory and a strong graphics card. Urdu fast shows a live draft meanwhile. Urdu only.", AwaazModels + "ggml-turbo-urdu-awaaz-q8_0.bin", KeepsUp: false)
    {
        UrduOnly = true,
    };

    public static readonly SpeechModel Turbo = new(
        "turbo", "ggml-large-v3-turbo-q5_0.bin", "Accurate (large-v3-turbo)", 548,
        "Fewest mistakes and works for every language, but slow without a fast computer.",
        WhisperCppModels + "ggml-large-v3-turbo-q5_0.bin", KeepsUp: false);

    public static readonly SpeechModel Small = new(
        "small", "ggml-small-q5_1.bin", "Fast (small)", 181,
        "Faster but makes many more mistakes in Urdu.", WhisperCppModels + "ggml-small-q5_1.bin", KeepsUp: false);

    public static readonly SpeechModel Base = new(
        "base", "ggml-base-q5_1.bin", "Fastest (base)", 57,
        "Very fast, low accuracy. For weak computers only.", WhisperCppModels + "ggml-base-q5_1.bin", KeepsUp: true);

    public static IReadOnlyList<SpeechModel> All { get; } = [UrduAccurate, UrduFast, Turbo, Small, Base];

    public static SpeechModel FromKey(string? key) =>
        All.FirstOrDefault(m => m.Key == key) ?? UrduAccurate;
}
