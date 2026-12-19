using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.DataAccess;

namespace ElsaMina.Commands.Badges.HallOfFame;

/// <summary>
/// The room's hall of fame, ranked as the halloffame command ranks it.
/// </summary>
public class HallOfFameAction : IBotAction
{
    private const int TOP_COUNT = 10;

    private readonly IBotDbContextFactory _dbContextFactory;

    public HallOfFameAction(IBotDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public string Name => "hall_of_fame";

    public string Description =>
        "Get this room's hall of fame: the players with the most tournament trophies, best first, with their " +
        "trophies.";

    public string ParametersJsonSchema => """{ "type": "object", "properties": {} }""";

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var trophies = (await RoomBadges.LoadAsync(_dbContextFactory, context.RoomId, cancellationToken))
            .Where(badge => badge.IsTrophy)
            .ToArray();
        if (trophies.Length == 0)
        {
            return "This room has no tournament trophies.";
        }

        var records = HallOfFameRanking.Rank(trophies);
        var lines = records.Take(TOP_COUNT).Select((record, index) =>
            $"#{index + 1} {record.UserName}: {record.Total} trophies ({record.Solo} solo, {record.Team} team): " +
            string.Join(", ", record.Badges.Select(badge => badge.Name)));
        return $"Hall of fame of this room ({records.Length} players):\n{string.Join('\n', lines)}";
    }
}
