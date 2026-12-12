using ElsaMina.Core.Services.Http;

namespace ElsaMina.Commands.Misc.Wiki;

/// <summary>
/// Builds requests to a MediaWiki API. The bot's default User-Agent poses as Chrome, and Wikimedia answers 429
/// "We suspect this request is automated" to a browser User-Agent over HTTP/1.1 (what .NET sends): its robot policy
/// (https://w.wiki/4wJS) asks bots for a User-Agent naming the client and how to reach its maintainers.
/// </summary>
public static class WikiApiRequest
{
    public const string USER_AGENT =
        "ElsaMina/2.0 (+https://github.com/SlimSeb/Elsa-Mina; Pokemon Showdown chat bot)";

    public static HttpRequest Get(string apiUrl, IEnumerable<KeyValuePair<string, string>> queryParameters)
    {
        return HttpRequest.Get(apiUrl)
            .WithQueryParameters(queryParameters)
            .WithHeader("User-Agent", USER_AGENT)
            .WithHeader("Accept", "application/json");
    }
}
