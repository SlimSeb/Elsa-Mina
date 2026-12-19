using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Battles.Commands;

/// <summary>
/// Stops laddering, as "laddering off" does.
/// </summary>
public class StopLadderingAction : IBotAction
{
    private readonly ILadderingService _ladderingService;

    public StopLadderingAction(ILadderingService ladderingService)
    {
        _ladderingService = ladderingService;
    }

    public string Name => "stop_laddering";

    public string Description =>
        "Stop the bot's own laddering: it searches no new battle, and finishes the one it is playing.";

    public string ParametersJsonSchema => """{ "type": "object", "properties": {} }""";

    public Rank RequiredRank => Rank.Regular;
    public bool IsWhitelistOnly => true;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (!_ladderingService.IsLaddering)
        {
            return Task.FromResult("The bot was not laddering.");
        }

        _ladderingService.Stop();
        return Task.FromResult("Laddering stopped: the bot searches no new battle, and finishes the one it is " +
                               "playing, if any.");
    }
}
