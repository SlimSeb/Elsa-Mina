using ElsaMina.Core.Services.Teams;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A team ready to import. <paramref name="IsValidated"/> is false when the server did not answer whether it is legal.
/// </summary>
public sealed record BuiltTeam(IReadOnlyList<PokemonSet> Sets, WinEstimate Estimate, bool IsValidated);
