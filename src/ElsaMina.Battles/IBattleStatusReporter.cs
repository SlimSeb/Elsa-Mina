namespace ElsaMina.Battles;

/// <summary>
/// What the battle bot is doing: its strategy, laddering, the battles it plays, its ladder ratings, its results
/// since it started and whether its battles are saved.
/// </summary>
public interface IBattleStatusReporter
{
    /// <summary>
    /// One line per item, labels padded to line up in a code block. <paramref name="withReplays"/> adds where the
    /// replays are saved, a path on the bot's server.
    /// </summary>
    Task<IReadOnlyList<string>> DescribeAsync(bool withReplays, CancellationToken cancellationToken = default);
}
