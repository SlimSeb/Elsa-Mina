namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// What the deep search found for a decision, per candidate in the one-turn search's order.
/// </summary>
/// <param name="Scores">Each candidate's deep score on the value's [-1, 1] scale (NaN when no state searched it).</param>
/// <param name="Shares">Each candidate's share of MCTS's root visits, averaged over the states searched.</param>
/// <param name="Searched">How many states were searched.</param>
/// <param name="Choice">The candidate it plays, null when it fell back on the one-turn search.</param>
/// <param name="Failure">Why it fell back, null when it chose.</param>
public sealed record DeepSearchResult(double[] Scores, double[] Shares, int Searched, int? Choice, string Failure)
{
    public static DeepSearchResult Failed(string reason) => new([], [], 0, null, reason);
}
