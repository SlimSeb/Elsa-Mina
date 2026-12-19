namespace ElsaMina.Battles.Challenges;

public enum ChallengeResult
{
    Sent,

    /// <summary>
    /// No team for the format, or none the server validates.
    /// </summary>
    NoTeam,

    /// <summary>
    /// No valid team among those checked, and the rate limit stopped the bot from checking the others.
    /// </summary>
    TeamsNotChecked
}
