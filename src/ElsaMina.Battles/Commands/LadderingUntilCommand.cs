using System.Globalization;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Battles.Commands;

/// <summary>
/// Ladders until the bot's Elo reaches a target, e.g. "ladderinguntil 2200, gen9randombattle".
/// </summary>
[NamedCommand("ladderinguntil", Aliases = ["ladderuntil"])]
public class LadderingUntilCommand : Command
{
    private readonly ILadderingService _ladderingService;

    public LadderingUntilCommand(ILadderingService ladderingService)
    {
        _ladderingService = ladderingService;
    }

    public override bool IsWhitelistOnly => true;
    public override bool IsAllowedInPrivateMessage => true;

    public override Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var arguments = (context.Target ?? string.Empty).Split(',', 2, StringSplitOptions.TrimEntries);
        if (arguments.Length != 2
            || !int.TryParse(arguments[0], NumberStyles.None, CultureInfo.InvariantCulture, out var targetElo)
            || targetElo <= 0
            || string.IsNullOrEmpty(arguments[1]))
        {
            context.Reply("Usage: ladderinguntil <elo>, <format> (\"laddering off\" stops it).");
            return Task.CompletedTask;
        }

        var format = arguments[1];
        context.Reply($"Laddering started in format {format} until the bot's Elo there reaches {targetElo}.");
        _ladderingService.StartUntil(format, targetElo, elo =>
            context.Reply($"Elo {elo} in {format} reached the target of {targetElo}: laddering stopped."));
        return Task.CompletedTask;
    }
}
