using System.Net;
using System.Text.RegularExpressions;

namespace ElsaMina.Core.Services.Http;

public partial class HttpException : Exception
{
    private const int MAX_CONTENT_SUMMARY_LENGTH = 200;

    // Le résumé ne garde que le début du corps : inutile de nettoyer toute une grosse page d'erreur
    private const int MAX_SUMMARIZED_CONTENT_LENGTH = 16_384;

    private static readonly char[] QUERY_DELIMITERS = ['?', '#'];

    public HttpException(HttpStatusCode statusCode, string content)
        : this(statusCode, content, requestMethod: null, requestUri: null, isBotChallenge: false)
    {
    }

    public HttpException(HttpStatusCode statusCode, string content, string requestMethod, Uri requestUri,
        bool isBotChallenge)
    {
        StatusCode = statusCode;
        ResponseContent = content;
        RequestMethod = requestMethod;
        RequestTarget = ToLoggableTarget(requestUri);
        IsBotChallenge = isBotChallenge;
        ContentSummary = Summarize(content);
    }

    public HttpStatusCode StatusCode { get; }
    public string ResponseContent { get; }

    /// <summary>
    /// Méthode de la requête (GET, POST...), null si inconnue
    /// </summary>
    public string RequestMethod { get; }

    /// <summary>
    /// Schéma, hôte et chemin de la requête, null si inconnus. Jamais la query string ni les identifiants :
    /// ils peuvent contenir des clés d'API, et ce texte finit dans les logs et dans le chat
    /// </summary>
    public string RequestTarget { get; }

    /// <summary>
    /// Vrai quand une protection anti-bot (challenge Cloudflare) a répondu à la place du site
    /// </summary>
    public bool IsBotChallenge { get; }

    /// <summary>
    /// Début du corps de la réponse en texte brut (sans balises, styles ni scripts), pour les logs
    /// </summary>
    public string ContentSummary { get; }

    public override string Message
    {
        get
        {
            var request = RequestTarget == null ? "HTTP request" : $"{RequestMethod} {RequestTarget}";
            var challenge = IsBotChallenge ? " (bot challenge)" : string.Empty;
            var summary = string.IsNullOrEmpty(ContentSummary) ? string.Empty : $": {ContentSummary}";
            return $"{request} returned {(int)StatusCode} {StatusCode}{challenge}{summary}";
        }
    }

    private static string ToLoggableTarget(Uri uri)
    {
        if (uri == null)
        {
            return null;
        }

        if (uri.IsAbsoluteUri)
        {
            return uri.GetComponents(UriComponents.SchemeAndServer | UriComponents.Path, UriFormat.UriEscaped);
        }

        var original = uri.OriginalString;
        var queryStart = original.IndexOfAny(QUERY_DELIMITERS);
        return queryStart < 0 ? original : original[..queryStart];
    }

    private static string Summarize(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return string.Empty;
        }

        var text = content.Length > MAX_SUMMARIZED_CONTENT_LENGTH
            ? content[..MAX_SUMMARIZED_CONTENT_LENGTH]
            : content;
        try
        {
            text = StyleOrScriptRegex().Replace(text, " ");
            text = HtmlTagRegex().Replace(text, " ");
            text = WebUtility.HtmlDecode(text);
            text = WhitespaceRegex().Replace(text, " ").Trim();
        }
        catch (RegexMatchTimeoutException)
        {
            // Corps trop tordu pour être nettoyé à temps : on garde son début tel quel
            text = content.Trim();
        }

        return text.Length > MAX_CONTENT_SUMMARY_LENGTH
            ? string.Concat(text.AsSpan(0, MAX_CONTENT_SUMMARY_LENGTH), "...")
            : text;
    }

    [GeneratedRegex(@"<style\b[^>]*>.*?</style\s*>|<script\b[^>]*>.*?</script\s*>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline,
        Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex StyleOrScriptRegex();

    [GeneratedRegex("<[^>]*>", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s+", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex WhitespaceRegex();
}
