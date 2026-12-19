namespace ElsaMina.Battles.Challenges;

/// <summary>
/// Answers the challenges users send the bot, and sends the bot's.
/// </summary>
public interface IChallengeService
{
    /// <summary>
    /// Accepts <paramref name="challenger"/>'s challenge in <paramref name="format"/> with a team for it, or rejects it
    /// when there is none. Never throws: it runs in the background.
    /// </summary>
    Task HandleChallengeAsync(string challenger, string format, CancellationToken cancellationToken = default);

    /// <summary>
    /// Challenges <paramref name="user"/> in <paramref name="format"/> with a team for it, found as for accepting a
    /// challenge. <see cref="ChallengeResult.Sent"/> only means the challenge left: the user can still reject it, be
    /// offline or block challenges. Callers check the bot is not laddering first, as for accepting.
    /// </summary>
    Task<ChallengeResult> ChallengeAsync(string user, string format, CancellationToken cancellationToken = default);
}
