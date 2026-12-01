using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using Lusamine.WebSocketClient.Transport;

namespace ElsaMina.Core;

/// <summary>
/// Opens the WebSocket on the server's IPv4 addresses first, then its IPv6 ones, giving each a few seconds. .NET tries a
/// host's addresses one after the other in the system's order, IPv6 first, waiting for each: on a network whose IPv6 is
/// broken, connecting then takes minutes, past the client's 30s connect timeout. pkmn.bot (behind Cloudflare) has both.
/// </summary>
public sealed class Ipv4FirstWebSocketConnector : IWebSocketConnector, IDisposable
{
    // The client's defaults: a ping every 30s, and a connection dropped when its pong takes over 20s
    private static readonly TimeSpan KEEP_ALIVE_INTERVAL = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan KEEP_ALIVE_TIMEOUT = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan ADDRESS_CONNECT_TIMEOUT = TimeSpan.FromSeconds(5);

    private readonly HttpMessageInvoker _invoker = new(new SocketsHttpHandler { ConnectCallback = OpenStreamAsync });

    public async ValueTask<WebSocket> ConnectAsync(WebSocketConnectContext context, CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        try
        {
            socket.Options.KeepAliveInterval = KEEP_ALIVE_INTERVAL;
            socket.Options.KeepAliveTimeout = KEEP_ALIVE_TIMEOUT;
            foreach (var header in context.Headers)
            {
                socket.Options.SetRequestHeader(header.Key, header.Value);
            }

            await socket.ConnectAsync(context.Uri, _invoker, cancellationToken).ConfigureAwait(false);
            return socket;
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>
    /// IPv4 addresses first, each family in the order the system gave.
    /// </summary>
    public static IEnumerable<IPAddress> OrderIpv4First(IEnumerable<IPAddress> addresses) =>
        addresses.OrderBy(address => address.AddressFamily == AddressFamily.InterNetwork ? 0 : 1);

    private static async ValueTask<Stream> OpenStreamAsync(SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var endPoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endPoint.Host, cancellationToken).ConfigureAwait(false);
        var failures = new List<Exception>();
        foreach (var address in OrderIpv4First(addresses))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            using var attempt = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attempt.CancelAfter(ADDRESS_CONNECT_TIMEOUT);
            try
            {
                await socket.ConnectAsync(address, endPoint.Port, attempt.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException &&
                                              !cancellationToken.IsCancellationRequested)
            {
                // Unreachable or too slow: the next address
                socket.Dispose();
                failures.Add(exception);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new AggregateException($"Could not connect to any address of {endPoint.Host}", failures);
    }

    public void Dispose() => _invoker.Dispose();
}
