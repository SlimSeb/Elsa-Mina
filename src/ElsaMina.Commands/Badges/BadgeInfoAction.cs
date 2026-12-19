using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.DataAccess;

namespace ElsaMina.Commands.Badges;

/// <summary>
/// One of the room's badges, or the list of them, from the data the badge and badgelist commands show.
/// </summary>
public class BadgeInfoAction : IBotAction
{
    private const int MAX_LISTED_BADGES = 60;

    private readonly IBotDbContextFactory _dbContextFactory;

    public BadgeInfoAction(IBotDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public string Name => "badge_info";

    public string Description =>
        "Get one of this room's badges or tournament trophies (its kind and how many users hold it), or the list " +
        "of the room's badges when no badge is given.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "badge": { "type": "string", "description": "The badge's name or id. The list of the room's badges when left out." }
          }
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var badges = await RoomBadges.LoadAsync(_dbContextFactory, context.RoomId, cancellationToken);
        if (badges.Length == 0)
        {
            return "This room has no badges.";
        }

        var query = arguments.ReadString("badge");
        if (query.Length == 0)
        {
            var listed = badges.Take(MAX_LISTED_BADGES)
                .Select(badge => $"{badge.Name} ({RoomBadges.GetKind(badge)}, {badge.BadgeHolders.Count} holders)")
                .ToList();
            if (badges.Length > MAX_LISTED_BADGES)
            {
                listed.Add($"and {badges.Length - MAX_LISTED_BADGES} others");
            }

            return $"Badges of this room ({badges.Length}): {string.Join(", ", listed)}";
        }

        var found = RoomBadges.Find(badges, query);
        return found == null
            ? $"This room has no badge {query}: call badge_info without a badge for the list."
            : $"{found.Name} (id {found.Id}): a {RoomBadges.GetKind(found)} of this room, held by " +
              $"{found.BadgeHolders.Count} users.";
    }
}
