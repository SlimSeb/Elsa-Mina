using ElsaMina.Commands.TeamBuilding.Data;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// The files next to the networks, read once, the first time they are needed.
/// </summary>
public interface ITeamBuilderResources
{
    TeamVocabulary Vocabulary { get; }
    TeamBuilderData Data { get; }
}
