using System.Diagnostics;
using ElsaMina.Console.Startup;

namespace ElsaMina.UnitTests.Startup;

public class UrlRedactionProcessorTest
{
    [TestCase("https://api.example.com/v3/search?q=a&key=secret", "https://api.example.com")]
    [TestCase("https://discord.com/api/webhooks/1/secret", "https://discord.com")]
    [TestCase("secret", null)]
    [TestCase(null, null)]
    public void Test_OnEnd_ShouldOnlyKeepTheHost(string url, string expected)
    {
        // Arrange
        using var processor = new UrlRedactionProcessor();
        using var activity = new Activity("GET");
        activity.SetTag("url.full", url);

        // Act
        processor.OnEnd(activity);

        // Assert
        Assert.That(activity.GetTagItem("url.full"), Is.EqualTo(expected));
    }
}
