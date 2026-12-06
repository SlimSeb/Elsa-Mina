namespace ElsaMina.BattleAssistant;

/// <summary>
/// What one strategy makes of the decision a room waits for: a tab of the panel.
/// </summary>
public sealed record StrategyAdvice
{
    public required string RoomId { get; init; }

    /// <summary>The request it answers (<see cref="BattleAdvice.Rqid"/>).</summary>
    public required int Rqid { get; init; }

    /// <summary>The strategy (<see cref="StrategyStatus.Name"/>).</summary>
    public required string Strategy { get; init; }

    public required AnalysisStatus Status { get; init; }

    /// <summary>Why it didn't run, or ran differently (the deep search fell back on the one-turn search).</summary>
    public string? Message { get; init; }

    /// <summary>
    /// What the rows' numbers are: a model's probabilities, the one-turn search's (also when the deep search fell back
    /// on it), or the deep search's.
    /// </summary>
    public StrategyKind Kind { get; init; } = StrategyKind.Model;

    /// <summary>What the rows' bars and scores are, for the panel.</summary>
    public string? Legend { get; init; }

    /// <summary>The model's value of the position: about -1 (lost) to +1 (won).</summary>
    public double? Value { get; init; }

    /// <summary>The action it recommends.</summary>
    public int? Best { get; init; }

    /// <summary>The choices it looked at: every legal one for a model, the candidates for a search.</summary>
    public IReadOnlyList<SpreadEntry> Rows { get; init; } = [];

    /// <summary>
    /// The deep search: the candidates MCTS can't separate, within <see cref="TieMargin"/> of its best score, when
    /// there are several (the one-turn score chose among them); empty otherwise.
    /// </summary>
    public IReadOnlyList<int> Tied { get; init; } = [];

    /// <summary>The deep search: how close two of MCTS's scores must be to count as a tie.</summary>
    public double? TieMargin { get; init; }

    /// <summary>The one-turn search answered what the opponent chose before in the same matchup.</summary>
    public bool UsesHistory { get; init; }

    /// <summary>The deep search: the one-turn search it ran first, the one-turn tab's advice.</summary>
    public StrategyAdvice? OneTurn { get; init; }
}
