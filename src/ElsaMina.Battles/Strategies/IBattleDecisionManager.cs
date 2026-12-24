namespace ElsaMina.Battles.Strategies;

public interface IBattleDecisionManager
{
    BattleDecisionStrategy ActiveStrategy { get; set; }

    /// <summary>
    /// How well the active strategy's search works.
    /// </summary>
    BattleSearchStatus SearchStatus { get; }

    bool TrySetStrategy(string strategyName, out BattleDecisionStrategy strategy);
    IReadOnlyList<BattleDecisionStrategy> AvailableStrategies { get; }
}
