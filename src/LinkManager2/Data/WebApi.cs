using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace LinkManager2.Data;

/// <summary>What the website does for the app: send links by email, check them and delete the account. A session it does not take is thrown, for <see cref="SessionRetry"/> to renew it.</summary>
public static class WebApi
{
    private const string Base = "https://lm.aelbak.dev";

    /// <summary>The most characters the message of a link shared by email may have, as the web takes it.</summary>
    public const int MaxShareMessage = 2000;

    /// <summary>The longest wait for an answer. Checking every link takes the most, as the web gives itself 25 seconds for it.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(40);

    private static readonly TimeSpan MaxConnectWait = TimeSpan.FromSeconds(10);
    private static readonly HttpClient Http = CreateClient();

    /// <summary>The client for the web API, which asks for its messages in the language of the app's texts.</summary>
    private static HttpClient CreateClient()
    {
        var http = new HttpClient(new SocketsHttpHandler { ConnectTimeout = MaxConnectWait }) { Timeout = MaxWait };
        http.DefaultRequestHeaders.AcceptLanguage.TryParseAdd(Strings.Get("App_LanguageTag"));
        return http;
    }

    /// <summary>
    /// Sends a request with a JSON body, empty when there is nothing to say: without one the host takes a POST for the
    /// form of another site and rejects it.
    /// </summary>
    private static async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object body, string bearer)
    {
        using var request = new HttpRequestMessage(method, Base + path) { Content = JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        var response = await Http.SendAsync(request);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
            return response;
        response.Dispose();
        throw new HttpRequestException("The session is no longer good", null, HttpStatusCode.Unauthorized);
    }

    /// <summary>
    /// Sends the item <paramref name="itemId"/> by email; null when it went, or else what the web says went wrong, in the language of the
    /// app, or only the status code when it says nothing.
    /// </summary>
    public static async Task<string?> SendEmailAsync(string itemId, string toEmail, string message, string bearer)
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "/api/share-email",
            new
            {
                item_id = itemId,
                to_email = toEmail,
                message,
            },
            bearer
        );
        if (response.IsSuccessStatusCode)
            return null;
        return TextIn(await response.Content.ReadAsStringAsync(), "error")
            ?? Strings.Format("Web_HttpErrorCode", (int)response.StatusCode);
    }

    /// <summary>Deletes the account with everything in it, for good.</summary>
    public static async Task DeleteAccountAsync(string bearer)
    {
        using var response = await SendAsync(HttpMethod.Delete, "/api/account", new { }, bearer);
        response.EnsureSuccessStatusCode();
    }

    public readonly record struct LinkCheckSummary(int Checked, int Ok, int Broken, int Pending);

    /// <summary>Checks every link again; null when the web could not.</summary>
    public static async Task<LinkCheckSummary?> CheckAllLinksAsync(string bearer)
    {
        using var response = await SendAsync(HttpMethod.Post, "/api/items/check-all", new { }, bearer);
        if (!response.IsSuccessStatusCode)
            return null;
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        int Count(string name) =>
            document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
                ? value.GetInt32()
                : 0;
        return new LinkCheckSummary(Count("checked"), Count("ok"), Count("broken"), Count("pending"));
    }

    /// <summary>Checks one link again and returns how it is; null when the web could not.</summary>
    public static async Task<string?> CheckLinkAsync(string itemId, string bearer)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/api/items/{itemId}/check", new { }, bearer);
        return response.IsSuccessStatusCode ? TextIn(await response.Content.ReadAsStringAsync(), "status") : null;
    }

    /// <summary>The text <paramref name="property"/> of an answer in JSON, or null when it has none.</summary>
    private static string? TextIn(string body, string property)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return
                document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty(property, out var value)
                && value.ValueKind == JsonValueKind.String
                && value.GetString() is { Length: > 0 } text
                ? text
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
