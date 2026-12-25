namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A team against the reference teams, at equal ratings: its average chance to win, and the share of those teams whose own
/// average is lower.
/// </summary>
public sealed record WinEstimate(double WinChance, double BetterThan);
