namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// Reads the team a user gives: a link to one (Pokepaste, Coup Critique, Showdown), or species separated by commas.
/// </summary>
public interface ITeamReader
{
    /// <exception cref="TeamBuilderException">The link or a species cannot be read.</exception>
    Task<IReadOnlyList<TeamSlot>> ReadAsync(string text, CancellationToken cancellationToken = default);
}
