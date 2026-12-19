using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Formats;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Tournaments;

/// <summary>
/// Creates a Showdown tournament in the room once the sender confirms, with the bot's rights in the room.
/// </summary>
public class CreateTournamentAction : IBotAction
{
    private const string ELIMINATION = "elimination";
    private const string ROUND_ROBIN = "roundrobin";
    private const int MIN_PLAYER_CAP = 2;
    private const int MAX_NAME_LENGTH = 80;

    private readonly IFormatsManager _formatsManager;

    public CreateTournamentAction(IFormatsManager formatsManager)
    {
        _formatsManager = formatsManager;
    }

    public string Name => "create_tournament";

    public string Description =>
        "Create a Pokémon Showdown tournament in this room, for room staff. It is only created once the user " +
        "confirms. Fill only what the user gives.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "format": { "type": "string", "description": "Showdown format id, e.g. gen9ou, gen9monotype, gen9randombattle" },
            "type": { "type": "string", "enum": ["elimination", "roundrobin"], "description": "elimination by default" },
            "player_cap": { "type": "integer", "description": "Most players allowed" },
            "autostart_minutes": { "type": "integer", "description": "Start the tournament after this many minutes" },
            "autodq_minutes": { "type": "integer", "description": "Disqualify players who do not battle within this many minutes" },
            "name": { "type": "string", "description": "A custom name, only when the user gives one" }
          },
          "required": ["format"]
        }
        """;

    public Rank RequiredRank => Rank.Driver;
    public bool RequiresConfirmation => true;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (context.IsPrivateMessage)
        {
            return Task.FromResult("Tournaments can only be created in a room.");
        }

        var format = arguments.ReadString("format").ToLowerAlphaNum();
        if (format.Length == 0)
        {
            return Task.FromResult("Missing the format.");
        }

        // Unknown when the server has not sent its formats yet: the server checks the format then
        var formats = _formatsManager.Formats.Select(name => name.ToLowerAlphaNum()).ToHashSet();
        if (formats.Count > 0 && !formats.Contains(format))
        {
            return Task.FromResult($"There is no format {format} on the server.");
        }

        var type = arguments.ReadString("type").ToLowerAlphaNum() == ROUND_ROBIN ? ROUND_ROBIN : ELIMINATION;
        var playerCap = arguments.ReadInt("player_cap");
        var create = playerCap >= MIN_PLAYER_CAP
            ? $"/tour create {format}, {type}, {playerCap}"
            : $"/tour create {format}, {type}";
        context.SendMessageIn(context.RoomId, create);

        var autostart = arguments.ReadInt("autostart_minutes");
        if (autostart > 0)
        {
            context.SendMessageIn(context.RoomId, $"/tour autostart {autostart}");
        }

        var autoDq = arguments.ReadInt("autodq_minutes");
        if (autoDq > 0)
        {
            context.SendMessageIn(context.RoomId, $"/tour autodq {autoDq}");
        }

        var name = CleanName(arguments.ReadString("name"));
        if (name.Length > 0)
        {
            context.SendMessageIn(context.RoomId, $"/tour name {name}");
        }

        return Task.FromResult($"The {type} {format} tournament was created: Showdown shows it in the room, " +
                               "unless the bot lacks the rights to create tournaments there.");
    }

    /// <summary>
    /// A line break or a pipe would let the name send other commands as the bot.
    /// </summary>
    private static string CleanName(string name)
    {
        var cleanName = new string(name.Where(character => character != '|' && !char.IsControl(character))
            .ToArray()).Trim();
        return cleanName.Length > MAX_NAME_LENGTH ? cleanName[..MAX_NAME_LENGTH] : cleanName;
    }
}
