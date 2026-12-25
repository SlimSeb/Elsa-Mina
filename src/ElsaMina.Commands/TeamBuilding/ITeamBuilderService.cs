namespace ElsaMina.Commands.TeamBuilding;

public interface ITeamBuilderService
{
    /// <summary>
    /// A legal team around a core, which can be empty.
    /// </summary>
    /// <exception cref="TeamBuilderException">The core is not legal, or no legal team was found.</exception>
    Task<BuiltTeam> BuildAsync(IReadOnlyList<TeamSlot> core, CancellationToken cancellationToken = default);
}
