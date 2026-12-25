using ElsaMina.Core.Services.Teams;

namespace ElsaMina.Battles.Challenges;

/// <summary>
/// Asks the server whether a team is valid in a format (/vtm).
/// </summary>
public interface ITeamValidator : ITeamLegalityChecker
{
    /// <summary>
    /// A popup from the server: the answer to the pending validation, if it is one.
    /// </summary>
    void OnPopup(string popup);
}
