using System.Net;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Http;
using ElsaMina.Logging;

namespace ElsaMina.Commands.Misc.Wiki;

/// <summary>
/// Logs a failed wiki search with what it takes to understand it (wiki, search, status, what the site answered)
/// and tells the user whether the site refused the bot or something else went wrong.
/// </summary>
public static class WikiSearchFailures
{
    public static void Report(IContext context, string commandName, string apiUrl, Exception exception)
    {
        var wikiHost = new Uri(apiUrl).Host;
        if (exception is HttpException
            {
                StatusCode: HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
            } httpException)
        {
            // The site, or the bot protection in front of it, refuses the bot: nothing to fix in the bot's code
            Log.Warning("{Command}: {WikiHost} refused the search for \"{Search}\": {Error}",
                commandName, wikiHost, context.Target, httpException.Message);
            context.ReplyRankAwareLocalizedMessage("wiki_site_refused", wikiHost, (int)httpException.StatusCode);
            return;
        }

        Log.Error(exception, "{Command}: the search for \"{Search}\" on {WikiHost} failed",
            commandName, context.Target, wikiHost);
        context.ReplyRankAwareLocalizedMessage("wiki_error");
    }
}
