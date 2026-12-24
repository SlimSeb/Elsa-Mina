using System.Diagnostics;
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
    void RecordLadderRating(string format, double elo, double gxe);

    /// <summary>
    /// The trace of a decision, null when nobody listens; the search tools' requests show inside it.
    /// </summary>
    Activity StartDecision(BattleDecisionStrategy strategy, BattleContext context);
}
