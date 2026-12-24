using System.Diagnostics;
using System.Diagnostics.Metrics;
using ElsaMina.Battles.Results;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Core.Services.Telemetry;

namespace ElsaMina.Battles.Telemetry;

public sealed class BattleTelemetryService : IBattleTelemetryService, IDisposable
{
    private const string UNKNOWN_FORMAT = "unknown";

    // The bot's meter name: the exporter already listens to it
    private readonly Meter _meter = new(TelemetryService.METER_NAME);
    private readonly Counter<long> _decisions;
    private readonly Histogram<double> _decisionDuration;
    private readonly Counter<long> _battlesEnded;
    private readonly Gauge<double> _elo;
    private readonly Gauge<double> _gxe;
    private readonly ITelemetryService _telemetryService;

    public BattleTelemetryService(IShowdownSimulator simulator, IMctsEngine engine,
        ITelemetryService telemetryService)
    {
        _telemetryService = telemetryService;
        _decisions = _meter.CreateCounter<long>("battles.decisions",
            description: "Total Gladion battle decisions, by what they came from");
        _decisionDuration = _meter.CreateHistogram<double>("battles.decision.duration_ms", unit: "ms",
            description: "Gladion battle decision duration in milliseconds");
        _battlesEnded = _meter.CreateCounter<long>("battles.ended",
            description: "Total battles the bot finished, by outcome");
        _elo = _meter.CreateGauge<double>("battles.ladder.elo",
            description: "The bot's ladder Elo when it was last looked up");
        _gxe = _meter.CreateGauge<double>("battles.ladder.gxe",
            description: "The bot's ladder GXE when it was last looked up");
        _meter.CreateObservableGauge("battles.search.available",
            () => new[] { Availability("simulator", simulator.IsAvailable), Availability("engine", engine.IsAvailable) },
            description: "Whether each of the battle search's tools is available (1) or off (0)");
    }

    public void RecordDecision(BattleDecisionStrategy strategy, BattleDecisionSource source, TimeSpan duration)
    {
        _decisions.Add(1,
            new KeyValuePair<string, object>("strategy", strategy.GetName()),
            new KeyValuePair<string, object>("source", source.ToString()));
        _decisionDuration.Record(duration.TotalMilliseconds,
            new KeyValuePair<string, object>("strategy", strategy.GetName()));
    }

    public void RecordBattleEnded(string format, BattleDecisionStrategy strategy, BattleOutcome outcome) =>
        _battlesEnded.Add(1,
            new KeyValuePair<string, object>("format", string.IsNullOrEmpty(format) ? UNKNOWN_FORMAT : format),
            new KeyValuePair<string, object>("strategy", strategy.GetName()),
            new KeyValuePair<string, object>("outcome", outcome.ToString()));

    public void RecordLadderRating(string format, double elo, double gxe)
    {
        var tag = new KeyValuePair<string, object>("format", format);
        _elo.Record(elo, tag);
        _gxe.Record(gxe, tag);
    }

    public Activity StartDecision(BattleDecisionStrategy strategy, BattleContext context)
    {
        var activity = _telemetryService.StartActivity("battle.decision");
        activity?.SetTag("strategy", strategy.GetName());
        activity?.SetTag("room", context.RoomId);
        activity?.SetTag("turn", context.Tracked.Turn);
        return activity;
    }

    private static Measurement<int> Availability(string tool, bool isAvailable) =>
        new(isAvailable ? 1 : 0, new KeyValuePair<string, object>("tool", tool));

    public void Dispose() => _meter.Dispose();
}
