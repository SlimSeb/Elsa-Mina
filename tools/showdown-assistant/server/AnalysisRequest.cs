namespace ElsaMina.BattleAssistant;

/// <param name="Rqid">The request the advice answered (<see cref="BattleAdvice.Rqid"/>).</param>
/// <param name="Strategy">The strategy to run (<see cref="StrategyStatus.Name"/>).</param>
public sealed record AnalysisRequest(int Rqid, string? Strategy);
