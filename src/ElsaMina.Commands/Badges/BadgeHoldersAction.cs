using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.DataAccess;

namespace ElsaMina.Commands.Badges;

/// <summary>
/// Who holds one of the room's badges, as the badge command lists them.
/// </summary>
public class BadgeHoldersAction : IBotAction
{
    private readonly IBotDbContextFactory _dbContextFactory;

    public BadgeHoldersAction(IBotDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public string Name => "badge_holders";

    public string Description => "List the users who hold one of this room's badges or tournament trophies.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "badge": { "type": "string", "description": "The badge's name or id" }
          },
          "required": ["badge"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var query = arguments.ReadString("badge");
        if (query.Length == 0)
        {
            return "Missing the badge.";
        }

        var badges = await RoomBadges.LoadAsync(_dbContextFactory, context.RoomId, cancellationToken);
        var badge = RoomBadges.Find(badges, query);
        if (badge == null)
        {
            return $"This room has no badge {query}: call badge_info for the list.";
        }

        var holders = badge.BadgeHolders.Select(RoomBadges.GetHolderName)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
        return holders.Count == 0
            ? $"Nobody holds {badge.Name} yet."
            : $"Holders of {badge.Name} ({holders.Count}): {string.Join(", ", holders)}";
    }
}
