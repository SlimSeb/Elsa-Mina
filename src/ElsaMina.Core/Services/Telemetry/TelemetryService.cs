using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace ElsaMina.Core.Services.Telemetry;

public class TelemetryService : ITelemetryService
{
    public const string SERVICE_NAME = "elsa-mina";
    public const string ACTIVITY_SOURCE_NAME = "ElsaMina";
    public const string METER_NAME = "ElsaMina";

    private readonly ActivitySource _activitySource = new(ACTIVITY_SOURCE_NAME);
    private readonly Meter _meter = new(METER_NAME);

    private readonly Counter<long> _messagesReceived;
    private readonly Counter<long> _messagesSent;
    private readonly Counter<long> _commandsExecuted;
    private readonly Counter<long> _commandErrors;
    private readonly Histogram<double> _commandDuration;
    private readonly Counter<long> _webSocketReconnections;
    private readonly Counter<long> _httpRequestsTotal;
    private readonly Histogram<double> _httpRequestDuration;
    private readonly Counter<long> _httpRequestFailures;
    private readonly Histogram<double> _handlerDuration;
    private readonly Counter<long> _handlerErrors;
    private readonly Histogram<double> _incomingWait;
    private readonly Counter<long> _languageModelRequests;
    private readonly Histogram<double> _languageModelDuration;
    private readonly Counter<long> _botActions;

    public TelemetryService()
    {
        _messagesReceived = _meter.CreateCounter<long>("messages.received",
            description: "Total messages received from server");
        _messagesSent = _meter.CreateCounter<long>("messages.sent",
            description: "Total messages sent to server");
        _commandsExecuted = _meter.CreateCounter<long>("commands.executed",
            description: "Total commands executed");
        _commandErrors = _meter.CreateCounter<long>("commands.errors",
            description: "Total command execution errors");
        _commandDuration = _meter.CreateHistogram<double>("commands.duration_ms", unit: "ms",
            description: "Command execution duration in milliseconds");
        _webSocketReconnections = _meter.CreateCounter<long>("websocket.reconnections",
            description: "Total WebSocket reconnection events");
        _httpRequestsTotal = _meter.CreateCounter<long>("http.client.requests",
            description: "Total outbound HTTP requests");
        _httpRequestDuration = _meter.CreateHistogram<double>("http.client.request.duration_ms", unit: "ms",
            description: "Outbound HTTP request duration in milliseconds");
        _httpRequestFailures = _meter.CreateCounter<long>("http.client.failures",
            description: "Total outbound HTTP requests that got no response (timeout, connection error)");
        _handlerDuration = _meter.CreateHistogram<double>("handlers.duration_ms", unit: "ms",
            description: "Message handler duration in milliseconds");
        _handlerErrors = _meter.CreateCounter<long>("handlers.errors",
            description: "Total message handler errors");
        _incomingWait = _meter.CreateHistogram<double>("messages.incoming.wait_ms", unit: "ms",
            description: "How long received frames wait for their room's earlier ones, in milliseconds");
        _languageModelRequests = _meter.CreateCounter<long>("language_model.requests",
            description: "Total language model requests, by provider and outcome");
        _languageModelDuration = _meter.CreateHistogram<double>("language_model.duration_ms", unit: "ms",
            description: "Language model request duration in milliseconds");
        _botActions = _meter.CreateCounter<long>("bot_actions.executed",
            description: "Total actions called by the language model, by outcome");
    }

    public Activity StartActivity(string name) => _activitySource.StartActivity(name);

    public void RecordMessageReceived(string room, string type) =>
        _messagesReceived.Add(1,
            new KeyValuePair<string, object>("room", room),
            new KeyValuePair<string, object>("type", type));

    public void RecordMessageSent() => _messagesSent.Add(1);

    public void RecordCommandExecuted(string commandName, string status) =>
        _commandsExecuted.Add(1,
            new KeyValuePair<string, object>("command", commandName),
            new KeyValuePair<string, object>("status", status));

    public void RecordCommandError(string commandName) =>
        _commandErrors.Add(1,
            new KeyValuePair<string, object>("command", commandName));

    public void RecordCommandDuration(double milliseconds, string commandName) =>
        _commandDuration.Record(milliseconds,
            new KeyValuePair<string, object>("command", commandName));

    public void RecordWebSocketReconnection() => _webSocketReconnections.Add(1);

    public void RecordHttpRequest(string method, string host, int status) =>
        _httpRequestsTotal.Add(1,
            new KeyValuePair<string, object>("method", method),
            new KeyValuePair<string, object>("host", host),
            new KeyValuePair<string, object>("status", status));

    public void RecordHttpRequestDuration(double milliseconds, string method, string host) =>
        _httpRequestDuration.Record(milliseconds,
            new KeyValuePair<string, object>("method", method),
            new KeyValuePair<string, object>("host", host));

    public void RecordHttpRequestFailure(string method, string host, string error) =>
        _httpRequestFailures.Add(1,
            new KeyValuePair<string, object>("method", method),
            new KeyValuePair<string, object>("host", host),
            new KeyValuePair<string, object>("error", error));

    public void RecordHandlerDuration(double milliseconds, string handler) =>
        _handlerDuration.Record(milliseconds, new KeyValuePair<string, object>("handler", handler));

    public void RecordHandlerError(string handler) =>
        _handlerErrors.Add(1, new KeyValuePair<string, object>("handler", handler));

    public void RecordIncomingWait(double milliseconds) => _incomingWait.Record(milliseconds);

    public void RecordLanguageModelRequest(string provider, string outcome, double milliseconds)
    {
        _languageModelRequests.Add(1,
            new KeyValuePair<string, object>("provider", provider),
            new KeyValuePair<string, object>("outcome", outcome));
        _languageModelDuration.Record(milliseconds, new KeyValuePair<string, object>("provider", provider));
    }

    public void RecordBotAction(string action, string outcome) =>
        _botActions.Add(1,
            new KeyValuePair<string, object>("action", action),
            new KeyValuePair<string, object>("outcome", outcome));

    public void ObserveGauge(string name, string description, Func<int> getValue) =>
        _meter.CreateObservableGauge(name, getValue, description: description);
}
