using System.Net.WebSockets;
using ElsaMina.Core.Services.Config;
using ElsaMina.Logging;
using Lusamine.WebSocketClient;
using Lusamine.WebSocketClient.Events;
using Lusamine.WebSocketClient.Logging;

namespace ElsaMina.Core;

public class Client : IClient
{
    private const string WEB_SOCKET_LOG_TEMPLATE = "[WebSocket] {0}";

    /// <summary>
    /// pkmn.bot closes a connection with this code when the bot logs in from another one: two processes would keep
    /// logging each other out, so this one stops instead of reconnecting.
    /// </summary>
    public const WebSocketCloseStatus LOGGED_IN_ELSEWHERE = (WebSocketCloseStatus)4001;

    public static readonly TimeSpan RECONNECT_DELAY = TimeSpan.FromSeconds(30);

    // The arena closes every connection on its updates while battles go on, on the clock: a decision has 45s
    public static readonly TimeSpan ARENA_RECONNECT_DELAY = TimeSpan.FromSeconds(5);

    private readonly IConfiguration _configuration;
    private readonly WebSocketClient _webSocketClient;
    private readonly Ipv4FirstWebSocketConnector _connector;
    private readonly IAsyncEnumerable<string> _messages;
    private bool _disposed;

    public Client(IConfiguration configuration)
    {
        _configuration = configuration;

        // The library pings every 30s by default and drops a connection whose pong does not come back
        var builder = WebSocketClientBuilder.Create(Uri)
            .WithReconnect(context => GetReconnectDelay(context.CloseStatus, configuration.IsArena))
            .WithLogger(LogClientMessage, WebSocketLogLevel.Debug);
        if (configuration.IsArena)
        {
            // The arena's battles go on while the bot is away: reconnecting must not wait on a broken IPv6
            _connector = new Ipv4FirstWebSocketConnector();
            builder.WithConnector(_connector);
        }

        _webSocketClient = builder.Build();

        // Reading the Messages property is what allocates the inbound buffer. Doing it here, before the
        // connection starts, means nothing that arrives before the first enumeration can be dropped.
        _messages = ReadTextMessages(_webSocketClient.Messages);
    }

    private Uri Uri => new($"wss://{_configuration.Host}:{_configuration.Port}/showdown/websocket");

    /// <summary>
    /// How long to wait before reconnecting, or null to stay disconnected: when the bot logged in from another
    /// connection.
    /// </summary>
    public static TimeSpan? GetReconnectDelay(WebSocketCloseStatus? closeStatus, bool isArena)
    {
        if (closeStatus == LOGGED_IN_ELSEWHERE)
        {
            return null;
        }

        return isArena ? ARENA_RECONNECT_DELAY : RECONNECT_DELAY;
    }

    public IAsyncEnumerable<string> Messages => _messages;

    public event EventHandler<WebSocketDisconnectedEventArgs> Disconnected
    {
        add => _webSocketClient.Disconnected += value;
        remove => _webSocketClient.Disconnected -= value;
    }

    public event EventHandler<WebSocketConnectedEventArgs> Connected
    {
        add => _webSocketClient.Connected += value;
        remove => _webSocketClient.Connected -= value;
    }

    public bool IsConnected => _webSocketClient.IsConnected;

    public async Task Connect()
    {
        Log.Information("Connecting to : {0}", _webSocketClient.Uri);
        await _webSocketClient.StartAsync();
    }

    public async Task Close()
    {
        Log.Information("Closing connection");
        await _webSocketClient.StopAsync(WebSocketCloseStatus.NormalClosure);
    }

    public void Send(string message)
    {
        if (!_webSocketClient.TryPost(message))
        {
            Log.Warning("Could not queue message for sending : {0}", message);
        }
    }

    public async Task SendAsync(string message, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await _webSocketClient.SendAsync(message, cancellationToken);
    }

    private static async IAsyncEnumerable<string> ReadTextMessages(IAsyncEnumerable<WebSocketMessage> messages)
    {
        await foreach (var message in messages)
        {
            yield return message.Text;
        }
    }

    private static void LogClientMessage(WebSocketLogLevel level, string message, Exception exception)
    {
        switch (level)
        {
            case WebSocketLogLevel.Error:
                Log.Error(exception, WEB_SOCKET_LOG_TEMPLATE, message);
                break;
            case WebSocketLogLevel.Warning:
                Log.Warning(exception, WEB_SOCKET_LOG_TEMPLATE, message);
                break;
            case WebSocketLogLevel.Information:
                Log.Information(WEB_SOCKET_LOG_TEMPLATE, message);
                break;
            default:
                Log.Debug(WEB_SOCKET_LOG_TEMPLATE, message);
                break;
        }
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (_disposed)
        {
            return;
        }

        if (disposing)
        {
            _webSocketClient.Dispose();
            _connector?.Dispose();
        }

        _disposed = true;
    }

    ~Client()
    {
        Dispose(false);
    }
}
