namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// The turn's game for one guess of the opponent's sets, per candidate (NaN / 0 for a candidate without a valid turn):
/// its expected score against the opponent's predicted mix, and its weight in our equilibrium mix.
/// <paramref name="UsesHistory"/>: the prediction leaned on the opponent's earlier choices in this matchup.
/// </summary>
public sealed record GuessGame(double[] Scores, double[] OurMix, bool UsesHistory);
