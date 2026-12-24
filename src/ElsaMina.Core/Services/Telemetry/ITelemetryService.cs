using System.Diagnostics;

namespace ElsaMina.Core.Services.Telemetry;

public interface ITelemetryService
{
    Activity StartActivity(string name);

    void RecordMessageReceived(string room, string type);
    void RecordMessageSent();
    void RecordCommandExecuted(string commandName, string status);
    void RecordCommandError(string commandName);
    void RecordCommandDuration(double milliseconds, string commandName);
    void RecordWebSocketReconnection();
    void RecordHttpRequest(string method, string host, int status);
    void RecordHttpRequestDuration(double milliseconds, string method, string host);
    void RecordHttpRequestFailure(string method, string host, string error);
    void RecordHandlerDuration(double milliseconds, string handler);
    void RecordHandlerError(string handler);
    void RecordIncomingWait(double milliseconds);
    void RecordLanguageModelRequest(string provider, string outcome, double milliseconds);
    void RecordBotAction(string action, string outcome);

    /// <summary>
    /// Exports a value read each time the metrics are collected (a queue's length...).
    /// </summary>
    void ObserveGauge(string name, string description, Func<int> getValue);
}
