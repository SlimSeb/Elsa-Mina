using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Battles.Commands;

/// <summary>
/// What the battle bot is doing: its strategy, laddering, the battles it plays, its ladder ratings, its results
/// since it started and whether its battles are saved.
/// </summary>
[NamedCommand("battlestatus", "battleinfo", "ladderstatus")]
public class BattleStatusCommand : Command
{
    private readonly IBattleStatusReporter _battleStatusReporter;

    public BattleStatusCommand(IBattleStatusReporter battleStatusReporter)
    {
        _battleStatusReporter = battleStatusReporter;
    }

    public override bool IsWhitelistOnly => true;
    public override bool IsAllowedInPrivateMessage => true;

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var lines = await _battleStatusReporter.DescribeAsync(withReplays: true, cancellationToken);
        context.Reply($"!code {string.Join('\n', lines)}");
    }
}
