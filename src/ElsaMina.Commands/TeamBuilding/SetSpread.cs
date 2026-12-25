namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A nature and EVs, with the IVs and abilities of the analysis they come from, if any.
/// </summary>
public sealed record SetSpread(
    string Nature,
    int[] EffortValues,
    int?[] IndividualValues,
    IReadOnlyList<string> Abilities);
