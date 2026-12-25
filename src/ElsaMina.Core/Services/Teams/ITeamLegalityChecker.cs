namespace ElsaMina.Core.Services.Teams;

/// <summary>
/// Asks the server whether a team is legal in a format: it always applies the current bans. Implemented by the Battles
/// project, which already validates the teams it plays.
/// </summary>
public interface ITeamLegalityChecker
{
    /// <summary>
    /// True when the server says the team is valid, false when it rejects it, null without an answer (no reply in
    /// time, rate limited, unknown format).
    /// </summary>
    Task<bool?> ValidateAsync(string packedTeam, string format, CancellationToken cancellationToken = default);
}
