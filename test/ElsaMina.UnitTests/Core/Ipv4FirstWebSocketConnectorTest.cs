using System.Net;
using ElsaMina.Core;

namespace ElsaMina.UnitTests.Core;

[TestFixture]
public class Ipv4FirstWebSocketConnectorTest
{
    private static readonly IPAddress FIRST_IPV6 = IPAddress.Parse("2606:4700:3036::6815:13cb");
    private static readonly IPAddress SECOND_IPV6 = IPAddress.Parse("2606:4700:3037::ac43:be2d");
    private static readonly IPAddress FIRST_IPV4 = IPAddress.Parse("172.67.190.45");
    private static readonly IPAddress SECOND_IPV4 = IPAddress.Parse("104.21.19.203");

    [Test]
    public void Test_OrderIpv4First_ShouldPutIpv4AddressesFirst_InTheSystemsOrder()
    {
        // Arrange: the order macOS gives on a network with IPv6
        IPAddress[] addresses = [FIRST_IPV6, FIRST_IPV4, SECOND_IPV6, SECOND_IPV4];

        // Act
        var ordered = Ipv4FirstWebSocketConnector.OrderIpv4First(addresses);

        // Assert
        Assert.That(ordered, Is.EqualTo(new[] { FIRST_IPV4, SECOND_IPV4, FIRST_IPV6, SECOND_IPV6 }));
    }
}
