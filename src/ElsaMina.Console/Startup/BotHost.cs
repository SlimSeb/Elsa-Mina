using ElsaMina.Core;
using ElsaMina.Core.Services.Dispatch;
using ElsaMina.Logging;
using Lusamine.WebSocketClient.Events;

namespace ElsaMina.Console.Startup;

public sealed class BotHost
{
    // Le script de déploiement envoie un SIGTERM puis attend 10s avant de kill le process
    private static readonly TimeSpan SHUTDOWN_TIMEOUT = TimeSpan.FromSeconds(8);

    private readonly IBot _bot;
    private readonly IClient _client;
    private readonly IIncomingMessageDispatcher _dispatcher;
    private readonly bool _exitsWhenConnectionIsLost;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Lock _shutdownLock = new();
    private Task _shutdownTask;

    /// <param name="exitsWhenConnectionIsLost">Exit with an error code when the client stops reconnecting, for whatever
    /// runs the bot to start it again (pkmn.bot, where the bot must come back to its battles)</param>
    public BotHost(IBot bot, IClient client, IIncomingMessageDispatcher dispatcher, bool exitsWhenConnectionIsLost = false)
    {
        _bot = bot;
        _client = client;
        _dispatcher = dispatcher;
        _exitsWhenConnectionIsLost = exitsWhenConnectionIsLost;
    }

    public void Start()
    {
        _ = RunMessagePumpAsync();
        _client.Disconnected += OnClientDisconnected;
        _client.Connected += OnClientConnected;
    }

    public async Task RunAsync()
    {
        await _bot.StartAsync();
        await _stopped.Task;
    }

    /// <summary>
    /// Flush le taf en attente et laisse <see cref="RunAsync"/> se terminer. On peut l'appeler plusieurs fois sans pb
    /// </summary>
    public Task ShutdownAsync()
    {
        lock (_shutdownLock)
        {
            return _shutdownTask ??= RunShutdownAsync();
        }
    }

    private async Task RunShutdownAsync()
    {
        using var timeout = new CancellationTokenSource(SHUTDOWN_TIMEOUT);
        try
        {
            await _bot.StopAsync(timeout.Token);
        }
        finally
        {
            _stopped.TrySetResult();
        }
    }

    private async Task RunMessagePumpAsync()
    {
        try
        {
            // La lecture reste séquentielle pour que le dispatcher voie les frames dans l'ordre d'arrivée ; ensuite il traite
            // les frames de chaque room dans l'ordre, et les rooms différentes en parallèle
            await foreach (var message in _client.Messages)
            {
                await _dispatcher.DispatchAsync(message);
            }
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Message pump stopped unexpectedly");
        }
    }

    private void OnClientDisconnected(object sender, WebSocketDisconnectedEventArgs info)
    {
        Log.Warning(
            "Disconnected. Reason: {reason}, Status: {status}, Desc: {desc}, Exception: {ex}, Reconnecting: {reconnecting}",
            info.Reason,
            info.CloseStatus?.ToString() ?? string.Empty,
            info.CloseStatusDescription ?? string.Empty,
            info.Exception?.Message ?? string.Empty,
            info.WillReconnect
        );
        _bot.OnDisconnect();

        if (info.CloseStatus == Client.LOGGED_IN_ELSEWHERE)
        {
            // Another process logged in as the bot: it plays from now on, and this one stops for good (exit code 0, so
            // whatever restarts the bot on a crash leaves it stopped)
            Log.Error("Another process logged in as the bot. Exiting");
            _ = ShutdownAsync();
            return;
        }

        if (!info.WillReconnect && _exitsWhenConnectionIsLost && !IsShuttingDown)
        {
            // The client takes some lost connections (a socket aborted by the keep-alive) for closed on purpose and stops
            // there: an error exit code has the bot started again, back in time for its battles
            Log.Error("The connection is lost for good. Exiting to be started again");
            Environment.ExitCode = 1;
            _ = ShutdownAsync();
        }
    }

    private bool IsShuttingDown
    {
        get
        {
            lock (_shutdownLock)
            {
                return _shutdownTask != null;
            }
        }
    }

    private void OnClientConnected(object sender, WebSocketConnectedEventArgs info)
    {
        if (!info.IsReconnect)
        {
            return;
        }

        Log.Warning("Reconnected after {0} attempt(s), downtime : {1}", info.Attempt, info.Downtime);
        _bot.OnReconnect();
    }
}
