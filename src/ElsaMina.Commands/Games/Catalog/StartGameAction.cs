using System.Text.Json;
using System.Text.Json.Nodes;
using ElsaMina.Commands.Arcade.Events;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.Catalog;

/// <summary>
/// Starts a game with its own start command, as if the user typed it: same checks, same messages. The command runs
/// once the model has answered, a few seconds after the user's message, like a command typed then.
/// </summary>
public class StartGameAction : IBotAction
{
    private static readonly string PARAMETERS_SCHEMA = new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["game"] = new JsonObject
            {
                ["type"] = "string",
                ["enum"] = new JsonArray(GamesCatalog.Games.Select(game => (JsonNode)game.Command).ToArray()),
                ["description"] = "The game's id, as list_games gives it"
            }
        },
        ["required"] = new JsonArray("game")
    }.ToJsonString();

    private readonly ICommandInvoker _commandInvoker;
    private readonly IArcadeEventsService _arcadeEventsService;

    public StartGameAction(ICommandInvoker commandInvoker, IArcadeEventsService arcadeEventsService)
    {
        _commandInvoker = commandInvoker;
        _arcadeEventsService = arcadeEventsService;
    }

    public string Name => "start_game";

    public string Description =>
        "Start one of the bot's games for the user, here: its board or announcement appears in the chat, then the " +
        "players use its buttons or commands. Call list_games first when unsure which game the user means.";

    public string ParametersJsonSchema => PARAMETERS_SCHEMA;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var gameId = arguments.ReadString("game").ToLowerInvariant();
        var game = GamesCatalog.Games.FirstOrDefault(info => info.Command == gameId);
        if (game == null)
        {
            return $"There is no game {gameId}: call list_games.";
        }

        var gameName = context.GetString(game.NameKey);
        if (context.IsPrivateMessage && !game.IsPlayableInPrivate)
        {
            return $"{gameName} cannot be played in private messages.";
        }

        if (!context.IsPrivateMessage && _arcadeEventsService.AreGamesMuted(context.RoomId))
        {
            return "Games are paused in this room while an arcade event is in progress.";
        }

        var isStarted = await _commandInvoker.TryInvokeAsync(context, game.Command, string.Empty, cancellationToken);
        return isStarted
            ? $"{gameName} was started: its board or announcement is in the chat."
            : $"This user may not start {gameName} here (it needs rank {game.RequiredRank} or higher).";
    }
}
