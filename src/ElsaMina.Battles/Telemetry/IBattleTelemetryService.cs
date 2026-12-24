using ElsaMina.Battles.Results;
using ElsaMina.Battles.Strategies;

namespace ElsaMina.Battles.Telemetry;

/// <summary>
/// The battle bot's metrics, exported with the bot's others.
/// </summary>
public interface IBattleTelemetryService
{
    void RecordDecision(BattleDecisionStrategy strategy, BattleDecisionSource source, TimeSpan duration);
    void RecordBattleEnded(string format, BattleDecisionStrategy strategy, BattleOutcome outcome);
}
