using System.Collections.Concurrent;
using System.Diagnostics;
using ElsaMina.Core.Services.Telemetry;
using ElsaMina.Logging;

namespace ElsaMina.Core.Handlers;

public class HandlerManager : IHandlerManager
{
    private readonly Lazy<IEnumerable<IHandler>> _registeredHandlers;
    private readonly ITelemetryService _telemetryService;

    private readonly ConcurrentDictionary<string, IHandler> _handlers = [];

    // Lazy : les handlers dépendent de services qui dépendent du bot => on les construit une fois le container prêt
    public HandlerManager(Lazy<IEnumerable<IHandler>> registeredHandlers, ITelemetryService telemetryService)
    {
        _registeredHandlers = registeredHandlers;
        _telemetryService = telemetryService;
    }

    public bool IsInitialized { get; private set; }

    public IEnumerable<IHandler> Handlers => _handlers.Values;

    public void Initialize()
    {
        if (IsInitialized)
        {
            return;
        }

        var handlers = _registeredHandlers.Value.ToList();
        foreach (var handler in handlers)
        {
            _handlers[handler.Identifier] = handler;
        }

        IsInitialized = true;
    }

    public async Task HandleMessageAsync(string[] parts, string roomId = null,
        CancellationToken cancellationToken = default)
    {
        var messageType = parts.Length > 1 ? parts[1] : null;
        var adequateHandlers = _handlers
            .Values
            .Where(handler => IsHandlerAdequate(handler, messageType));

        await Task.WhenAll(
            adequateHandlers.Select(handler => TryHandleMessageAsync(parts, roomId, handler, cancellationToken))
        );
    }

    private static bool IsHandlerAdequate(IHandler handler, string messageType)
    {
        if (!handler.IsEnabled)
        {
            return false;
        }

        var handledMessageTypes = handler.HandledMessageTypes;
        return handledMessageTypes is null or { Count: 0 }
               || (messageType != null && handledMessageTypes.Contains(messageType));
    }

    private async Task TryHandleMessageAsync(string[] parts, string roomId, IHandler handler,
        CancellationToken cancellationToken)
    {
        using var activity = _telemetryService.StartActivity($"handler.{handler.Identifier}");
        activity?.SetTag("room", roomId);
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await handler.HandleReceivedMessageAsync(parts, roomId, cancellationToken);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.AddException(exception);
            _telemetryService.RecordHandlerError(handler.Identifier);
            // Log ici et nulle part ailleurs : un handler qui plante doit pas cacher les résultats des autres, ni être loggé 2 fois
            Log.Error(exception, "Error while handling message in handler {Handler}", handler.Identifier);
        }
        finally
        {
            _telemetryService.RecordHandlerDuration(stopwatch.Elapsed.TotalMilliseconds, handler.Identifier);
        }
    }
}