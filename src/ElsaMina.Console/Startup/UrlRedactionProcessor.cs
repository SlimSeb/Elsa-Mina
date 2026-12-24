using System.Diagnostics;
using OpenTelemetry;

namespace ElsaMina.Console.Startup;

/// <summary>
/// Cuts the URLs of the HTTP spans down to their host before they are exported: some APIs take their key in the query
/// string, and webhooks have theirs in the path.
/// </summary>
public sealed class UrlRedactionProcessor : BaseProcessor<Activity>
{
    private const string URL_TAG = "url.full";

    public override void OnEnd(Activity data)
    {
        if (data.GetTagItem(URL_TAG) is not string url)
        {
            return;
        }

        // A null value removes the tag
        data.SetTag(URL_TAG, Uri.TryCreate(url, UriKind.Absolute, out var uri)
            ? uri.GetLeftPart(UriPartial.Authority)
            : null);
    }
}
