namespace ElsaMina.Commands.TeamBuilding;

public interface ITeamGenerator
{
    /// <summary>
    /// Fills what is missing of a team. Temperature 0 always takes the likeliest value.
    /// </summary>
    GeneratedTeam Fill(IReadOnlyList<TeamSlot> core, double temperature = 1.0);
}
