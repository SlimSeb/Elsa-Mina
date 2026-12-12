using System.Net;
using ElsaMina.Core.Services.Http;

namespace ElsaMina.UnitTests.Core.Services.Http;

public class HttpExceptionTest
{
    [Test]
    public void Test_ContentSummary_ShouldKeepOnlyTheText_WhenContentIsAnHtmlPage()
    {
        // Arrange
        const string content = """
                               <!DOCTYPE html>
                               <html lang="en">
                               <title>Wikimedia Error</title>
                               <style>* { margin: 0; padding: 0; }</style>
                               <script>var tracking = true;</script>
                               <p>We suspect this request is automated &amp; blocked it</p>
                               </html>
                               """;

        // Act
        var exception = new HttpException(HttpStatusCode.TooManyRequests, content);

        // Assert
        Assert.That(exception.ContentSummary,
            Is.EqualTo("Wikimedia Error We suspect this request is automated & blocked it"));
    }

    [Test]
    public void Test_ContentSummary_ShouldBeTruncated_WhenContentIsLong()
    {
        // Act
        var exception = new HttpException(HttpStatusCode.InternalServerError, new string('a', 500));

        // Assert
        Assert.That(exception.ContentSummary, Is.EqualTo(new string('a', 200) + "..."));
    }

    [Test]
    public void Test_Message_ShouldDescribeTheStatusAndContent_WhenRequestIsUnknown()
    {
        // Act
        var exception = new HttpException(HttpStatusCode.NotFound, "missing");

        // Assert
        Assert.That(exception.Message, Is.EqualTo("HTTP request returned 404 NotFound: missing"));
    }

    [Test]
    public void Test_Message_ShouldOnlyDescribeTheStatus_WhenContentIsEmpty()
    {
        // Act
        var exception = new HttpException(HttpStatusCode.BadGateway, "  ");

        // Assert
        Assert.That(exception.Message, Is.EqualTo("HTTP request returned 502 BadGateway"));
    }

    [Test]
    public void Test_RequestTarget_ShouldLeaveOutCredentialsQueryAndFragment_WhenUriIsAbsolute()
    {
        // Arrange
        var requestUri = new Uri("https://user:password@example.org:8443/w/api.php?key=secret#section");

        // Act
        var exception = new HttpException(HttpStatusCode.Forbidden, string.Empty, "GET", requestUri, false);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.RequestTarget, Is.EqualTo("https://example.org:8443/w/api.php"));
            Assert.That(exception.Message, Is.EqualTo("GET https://example.org:8443/w/api.php returned 403 Forbidden"));
        }
    }

    [Test]
    public void Test_RequestTarget_ShouldLeaveOutTheQuery_WhenUriIsRelative()
    {
        // Arrange
        var requestUri = new Uri("/w/api.php?key=secret", UriKind.Relative);

        // Act
        var exception = new HttpException(HttpStatusCode.Forbidden, string.Empty, "GET", requestUri, false);

        // Assert
        Assert.That(exception.RequestTarget, Is.EqualTo("/w/api.php"));
    }
}
