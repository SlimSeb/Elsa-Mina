using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Battles.Commands;

/// <summary>
/// Starts laddering, as the laddering and ladderinguntil commands do.
/// </summary>
public class StartLadderingAction : IBotAction
{
    private readonly ILadderingService _ladderingService;

    public StartLadderingAction(ILadderingService ladderingService)
    {
        _ladderingService = ladderingService;
    }

    public string Name => "start_laddering";

    public string Description =>
        "Make the bot's own battle account ladder in a format: it searches a new battle after each one ends, " +
        "until stop_laddering, or until its Elo reaches a target when one is given.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "format": { "type": "string", "description": "Showdown format id, e.g. gen9randombattle" },
            "target_elo": { "type": "integer", "minimum": 1, "description": "Stop once the bot's Elo reaches this. Never stops by itself when left out." }
          },
          "required": ["format"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool IsWhitelistOnly => true;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var format = arguments.ReadString("format").ToLowerAlphaNum();
        if (format.Length == 0)
        {
            return Task.FromResult("Missing the format.");
        }

        var targetElo = arguments.ReadInt("target_elo");
        if (targetElo == null)
        {
            _ladderingService.Start(format);
            return Task.FromResult($"Laddering started in {format}: the bot searches a new battle after each one " +
                                   "ends.");
        }

        if (targetElo <= 0)
        {
            return Task.FromResult("The target Elo must be positive.");
        }

        _ladderingService.StartUntil(format, targetElo.Value, elo =>
            context.Reply($"Elo {elo} in {format} reached the target of {targetElo}: laddering stopped."));
        return Task.FromResult($"Laddering started in {format} until the bot's Elo there reaches {targetElo}.");
    }
}
