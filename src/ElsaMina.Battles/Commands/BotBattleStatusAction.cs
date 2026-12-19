using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Battles.Commands;

/// <summary>
/// The battlestatus command's report, for every user: without where the replays are saved, a path on the server.
/// </summary>
public class BotBattleStatusAction : IBotAction
{
    private readonly IBattleStatusReporter _battleStatusReporter;

    public BotBattleStatusAction(IBattleStatusReporter battleStatusReporter)
    {
        _battleStatusReporter = battleStatusReporter;
    }

    public string Name => "bot_battle_status";

    public string Description =>
        "Get what the bot's own battle account is doing: its AI strategy, whether it is laddering, the battles it " +
        "is playing, its ladder ratings and its results since it started. Use for questions like \"are you " +
        "laddering?\" or \"what's your rating?\".";

    public string ParametersJsonSchema => """{ "type": "object", "properties": {} }""";

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var lines = await _battleStatusReporter.DescribeAsync(withReplays: false, cancellationToken);
        return $"The bot's battle status:\n{string.Join('\n', lines)}";
    }
}
