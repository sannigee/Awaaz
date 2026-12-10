namespace Awaaz.Core;

/// <summary>
/// Translation through the Gemini API with the user's own key (the one for online dictation): an official API,
/// unlike the free Google Translate endpoint, and good with Urdu written in English letters and with everyday
/// phrases. The text is sent to Google.
/// </summary>
public sealed class GeminiTranslator(OnlineSpeech gemini) : IOnlineTranslator
{
    public string Name => "Gemini";

    public int MaxCharacters => 4000;

    public async Task<string> TranslateAsync(string text, string from, string to, CancellationToken cancellationToken)
    {
        string prompt = (to == "ur"
            ? "Translate the text below into Urdu, written in Urdu script, in natural everyday Urdu."
            : "Translate the text below into English. It is Urdu, written in Urdu script or in English letters " +
              "(Roman Urdu); any part that is already English stays as it is.") +
            " Keep its line breaks and its meaning. Do not add notes, explanations, quotation marks or anything " +
            "else. Reply with the translation only.\n\nText:\n" + text;
        try
        {
            return await gemini.GenerateTextAsync(prompt, cancellationToken);
        }
        catch (OnlineSpeechException ex)
        {
            throw new OnlineTranslationException(ex.Message, ex.Unreachable, ex);
        }
    }

    public Task<bool> IsReachableAsync(CancellationToken cancellationToken) => gemini.IsReachableAsync(cancellationToken);
}

/// <summary>
/// The online translation service the user chose: Gemini (with their key) or the free Google Translate endpoint.
/// Without a Gemini key it is always Google Translate.
/// </summary>
public sealed class ChosenOnlineTranslator(IOnlineTranslator free, IOnlineTranslator gemini, Func<bool> useGemini) : IOnlineTranslator
{
    private IOnlineTranslator Current => useGemini() ? gemini : free;

    public string Name => Current.Name;

    public int MaxCharacters => Current.MaxCharacters;

    public Task<string> TranslateAsync(string text, string from, string to, CancellationToken cancellationToken) =>
        Current.TranslateAsync(text, from, to, cancellationToken);

    public Task<bool> IsReachableAsync(CancellationToken cancellationToken) => Current.IsReachableAsync(cancellationToken);
}
