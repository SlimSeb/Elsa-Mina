namespace ElsaMina.BattleAssistant;

public enum AnalysisStatus
{
    /// <summary>The strategy ran: <see cref="StrategyAdvice.Rows"/> holds its spread.</summary>
    Analyzed,

    /// <summary>Nothing to search (a forced switch, a single candidate): the rows are the model's own.</summary>
    Skipped,

    /// <summary>The request was answered or replaced since the advice.</summary>
    Stale,

    /// <summary>The strategy can't run here (no simulator, no engine...): see <see cref="StrategyAdvice.Message"/>.</summary>
    Unavailable,

    /// <summary>It failed or ran out of time: see <see cref="StrategyAdvice.Message"/>.</summary>
    Failed
}
