namespace ElsaMina.Commands.TeamBuilding;

public interface IWinPredictor
{
    /// <summary>
    /// A team against real ones people played, at equal ratings.
    /// </summary>
    WinEstimate Estimate(IReadOnlyList<TeamSlot> team);

    /// <summary>
    /// The chance that a team beats another one, at equal ratings.
    /// </summary>
    double Compare(IReadOnlyList<TeamSlot> team, IReadOnlyList<TeamSlot> opponent);
}
