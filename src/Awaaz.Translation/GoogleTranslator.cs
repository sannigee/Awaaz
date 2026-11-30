using System.Net;
using System.Text;
using System.Text.Json;
using Awaaz.Core;

namespace Awaaz.Translation;

/// <summary>
/// Google Translate through its free web endpoint (the one its browser tools use): no account or key, but
/// unofficial, so Google may limit or change it. The text is sent to Google.
/// </summary>
public sealed class GoogleTranslator(HttpClient http) : IOnlineTranslator
{
    private const string Host = "https://translate.googleapis.com/";

    // dt=t asks for the translated text only.
    private const string Endpoint = Host + "translate_a/single?client=gtx&dt=t";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public string Name => "Google Translate";

    // The endpoint takes about 5000 characters; a margin is left for the encoding.
    public int MaxCharacters => 4000;

    public async Task<string> TranslateAsync(string text, string from, string to, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);
        // Sent in the body, so long text does not make the address too long.
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Endpoint}&sl={from}&tl={to}")
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", text)]),
        };
        try
        {
            using var response = await http.SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                throw new OnlineTranslationException("Google Translate is refusing requests for now (too many).");
            if (!response.IsSuccessStatusCode)
                throw new OnlineTranslationException($"Google Translate answered with an error ({(int)response.StatusCode}).");

            await using var body = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var json = await JsonDocument.ParseAsync(body, cancellationToken: timeout.Token);
            return ReadTranslation(json.RootElement);
        }
        catch (HttpRequestException ex)
        {
            throw new OnlineTranslationException("No internet connection, or Google Translate could not be reached.", unreachable: true, ex);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OnlineTranslationException("Google Translate did not answer in time.", unreachable: true, ex);
        }
        catch (JsonException ex)
        {
            throw new OnlineTranslationException("Google Translate's answer could not be read.", inner: ex);
        }
    }

    // Any answer at all, even "not found" for the bare address, means the service can be reached.
    public async Task<bool> IsReachableAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, Host);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return true;
        }
        catch (HttpRequestException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    // The answer starts with a list of [translated, original, ...] pieces, roughly one per sentence.
    private static string ReadTranslation(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.Array)
            return string.Empty;
        var text = new StringBuilder();
        foreach (var piece in root[0].EnumerateArray())
        {
            if (piece.ValueKind == JsonValueKind.Array && piece.GetArrayLength() > 0 && piece[0].ValueKind == JsonValueKind.String)
                text.Append(piece[0].GetString());
        }
        return text.ToString();
    }
}
