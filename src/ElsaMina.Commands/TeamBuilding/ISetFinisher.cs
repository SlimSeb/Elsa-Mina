using ElsaMina.Core.Services.Teams;

namespace ElsaMina.Commands.TeamBuilding;

public interface ISetFinisher
{
    /// <summary>
    /// A set ready to import, with what the networks don't choose: the ability, EVs, nature and IVs.
    /// </summary>
    PokemonSet Finish(TeamSlot slot);

    /// <summary>
    /// The analysis spread closest to the set, null when none is close enough or fits its moves.
    /// </summary>
    SetSpread FindAnalysisSpread(TeamSlot slot);
}
