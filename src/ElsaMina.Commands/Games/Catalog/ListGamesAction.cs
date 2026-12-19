using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.Catalog;

public class ListGamesAction : IBotAction
{
    private readonly IConfiguration _configuration;

    public ListGamesAction(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    public string Name => "list_games";

    public string Description =>
        "List the games the bot can run: their id for start_game, whether they are solo, multiplayer or for the " +
        "whole room, the rank needed to start them, and their leaderboard command.";

    // Gemini refuses an object without properties: the filter gives it one
    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "mode": { "type": "string", "enum": ["Solo", "Multiplayer", "RoomWide"], "description": "Only the games of this kind, all of them when left out" }
          }
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var mode = arguments.ReadString("mode");
        var games = GamesCatalog.Games
            .Where(game => mode.Length == 0 || string.Equals(game.Mode.ToString(), mode,
                StringComparison.OrdinalIgnoreCase))
            .Select(game => Describe(game, context))
            .ToList();
        return Task.FromResult(games.Count == 0 ? $"No {mode} game." : string.Join("\n", games));
    }

    private string Describe(GameInfo game, IContext context)
    {
        var details = new List<string> { game.Mode.ToString(), $"started by {game.RequiredRank} or higher" };
        if (game.IsPlayableInPrivate)
        {
            details.Add("playable in private messages");
        }

        if (!string.IsNullOrEmpty(game.LeaderboardCommand))
        {
            details.Add($"leaderboard: {_configuration.Trigger}{game.LeaderboardCommand}");
        }

        return $"{game.Command}: {context.GetString(game.NameKey)} ({string.Join(", ", details)})";
    }
}
