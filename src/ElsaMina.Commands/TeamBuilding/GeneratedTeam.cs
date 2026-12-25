namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A filled in team. Its log-likelihood (the sum over what was drawn) is a proxy: it only compares teams made from the
/// same core.
/// </summary>
public sealed record GeneratedTeam(IReadOnlyList<TeamSlot> Slots, double LogLikelihood);
