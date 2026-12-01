using System.Net.WebSockets;
using ElsaMina.Core;

namespace ElsaMina.UnitTests.Core;

[TestFixture]
public class ClientTest
{
    [Test]
    public void Test_GetReconnectDelay_ShouldStayDisconnected_WhenBotLoggedInElsewhere()
    {
        // Act
        var delay = Client.GetReconnectDelay(Client.LOGGED_IN_ELSEWHERE, isArena: true);

        // Assert
        Assert.That(delay, Is.Null);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Test_GetReconnectDelay_ShouldReconnect_WhenServerClosedTheConnection(bool isArena)
    {
        // Act
        var delay = Client.GetReconnectDelay(WebSocketCloseStatus.NormalClosure, isArena);

        // Assert
        Assert.That(delay, Is.EqualTo(isArena ? Client.ARENA_RECONNECT_DELAY : Client.RECONNECT_DELAY));
    }

    [Test]
    public void Test_GetReconnectDelay_ShouldReconnect_WhenConnectionDiedWithoutClosing()
    {
        // Act
        var delay = Client.GetReconnectDelay(null, isArena: true);

        // Assert
        Assert.That(delay, Is.EqualTo(Client.ARENA_RECONNECT_DELAY));
    }
}
