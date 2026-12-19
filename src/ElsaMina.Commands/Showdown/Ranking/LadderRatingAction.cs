using System.Globalization;
using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Showdown.Ranking;

/// <summary>
/// A user's ladder ratings, from the same data as the rank command.
/// </summary>
public class LadderRatingAction : IBotAction
{
    private const int MAX_FORMATS = 10;

    private readonly IShowdownRanksProvider _showdownRanksProvider;

    public LadderRatingAction(IShowdownRanksProvider showdownRanksProvider)
    {
        _showdownRanksProvider = showdownRanksProvider;
    }

    public string Name => "ladder_rating";

    public string Description =>
        "Get a Showdown user's ladder ratings (Elo, GXE, wins and losses), in one format or in every format they " +
        "are rated in, best GXE first. Use it rather than guessing anyone's rating, yours included.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "user": { "type": "string", "description": "Showdown username: the asker's for their rating, your own for yours." },
            "format": { "type": "string", "description": "Only this format, e.g. gen9ou. Every format when left out." }
          },
          "required": ["user"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var userId = arguments.ReadString("user").ToLowerAlphaNum();
        if (userId.Length == 0)
        {
            userId = context.Sender.UserId;
        }

        var format = arguments.ReadString("format").ToLowerAlphaNum();
        var ratings = (await _showdownRanksProvider.GetRankingDataAsync(userId, cancellationToken) ?? [])
            .Where(rating => format.Length == 0 || rating.FormatId?.ToLowerAlphaNum() == format)
            .OrderByDescending(rating => rating.Gxe)
            .ToList();
        if (ratings.Count == 0)
        {
            return format.Length == 0
                ? $"{userId} has no ladder rating: they never played a rated battle, or the name is wrong."
                : $"{userId} has no rating in {format}.";
        }

        var lines = ratings.Take(MAX_FORMATS).Select(rating => string.Create(CultureInfo.InvariantCulture,
            $"{rating.FormatId}: Elo {rating.Elo:F0}, GXE {rating.Gxe:F1}%, {rating.Wins}-{rating.Losses} " +
            $"({rating.WinRate:F1}% won)")).ToList();
        if (ratings.Count > MAX_FORMATS)
        {
            lines.Add($"and {ratings.Count - MAX_FORMATS} other formats");
        }

        return $"Ladder ratings of {userId}:\n{string.Join('\n', lines)}";
    }
}
