using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Battles.Commands;

/// <summary>
/// Showdown's "allow ladder bots" setting for the bot's account: on, off, or switched to the other value without an
/// argument.
/// </summary>
[NamedCommand("ladderbots")]
public class LadderBotsCommand : Command
{
    private const string USAGE = "Usage: ladderbots [on|off|status]. Without an argument, switches the setting.";

    private readonly ILadderBotsService _ladderBotsService;

    public LadderBotsCommand(ILadderBotsService ladderBotsService)
    {
        _ladderBotsService = ladderBotsService;
    }

    public override bool IsWhitelistOnly => true;
    public override bool IsAllowedInPrivateMessage => true;

    public override Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var current = _ladderBotsService.AreBotsAllowed;
        var argument = context.Target?.Trim().ToLowerInvariant() ?? "";
        if (argument == "status")
        {
            context.Reply($"Ladder bots: {Describe(current)}.");
            return Task.CompletedTask;
        }

        bool? wanted = argument switch
        {
            "" => current == null ? null : !current.Value,
            "on" or "allow" => true,
            "off" or "block" => false,
            _ => null
        };
        if (wanted == null)
        {
            context.Reply(argument == "" ? $"The server hasn't sent the setting yet: say on or off. {USAGE}" : USAGE);
            return Task.CompletedTask;
        }

        _ladderBotsService.SetBotsAllowed(wanted.Value);
        context.Reply($"Ladder bots: {Describe(wanted)} (was {Describe(current)}). Only accounts registered as bots " +
                      "are concerned: an unregistered one is matched either way.");
        return Task.CompletedTask;
    }

    private static string Describe(bool? allowed) => allowed switch
    {
        true => "allowed",
        false => "blocked",
        null => "unknown"
    };
}
