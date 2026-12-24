using System.Globalization;
using System.Net;
using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Showdown.Ladder;

/// <summary>
/// The top of a ladder, from the same data as the ladder command, without its trends: those are saved each time
/// the command shows the ladder, which a lookup should not do.
/// </summary>
public class LadderTopAction : IBotAction
{
    private const int DEFAULT_COUNT = 10;
    private const int MAX_COUNT = 25;

    private readonly IHttpService _httpService;

    public LadderTopAction(IHttpService httpService)
    {
        _httpService = httpService;
    }

    public string Name => "ladder_top";

    public string Description =>
        "Get the top players of a Showdown ladder (rank, Elo, GXE, record), or only the players whose name starts " +
        "with a prefix, such as a team tag. Only for questions about a ladder, never to find out which user a " +
        "message is about.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "format": { "type": "string", "description": "Showdown format id, e.g. gen9ou, gen9randombattle" },
            "count": { "type": "integer", "minimum": 1, "maximum": 25, "description": "How many players, 10 when left out" },
            "prefix": { "type": "string", "description": "Only the players whose name starts with this" }
          },
          "required": ["format"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var format = arguments.ReadString("format").ToLowerAlphaNum();
        if (format.Length == 0)
        {
            return "Missing the format.";
        }

        var prefix = arguments.ReadString("prefix");
        var count = Math.Clamp(arguments.ReadInt("count") ?? DEFAULT_COUNT, 1, MAX_COUNT);

        IEnumerable<LadderPlayerDto> topList;
        try
        {
            var request = HttpRequest.Get(string.Format(LadderCommand.LADDER_RESOURCE_URL, format));
            var response = await _httpService.SendAsync<LadderDto>(request, cancellationToken);
            topList = response?.Data?.TopList;
        }
        catch (HttpException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            topList = null;
        }

        if (topList == null)
        {
            return $"No ladder for {format}: the format id may be wrong.";
        }

        var players = topList
            .Select((player, index) => (Player: player, Rank: index + 1))
            .Where(entry => entry.Player.Username?.Trim().StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true)
            .Take(count)
            .Select(entry => string.Create(CultureInfo.InvariantCulture,
                $"#{entry.Rank} {entry.Player.Username}: Elo {entry.Player.Elo:F0}, GXE {entry.Player.Gxe:F1}%, " +
                $"{entry.Player.Wins}-{entry.Player.Losses}"))
            .ToList();
        var among = prefix.Length == 0 ? string.Empty : $", among the names starting with {prefix.ToLowerInvariant()}";
        return players.Count == 0
            ? $"No player on the {format} ladder{among}."
            : $"Top of the {format} ladder{among}:\n{string.Join('\n', players)}";
    }
}
