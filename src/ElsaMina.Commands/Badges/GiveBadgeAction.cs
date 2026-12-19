using System.Text.Json;
using ElsaMina.Commands.Users.RoomUserData;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;
using ElsaMina.DataAccess;

namespace ElsaMina.Commands.Badges;

/// <summary>
/// Gives one of the room's badges to a user, as the givebadge command does, once the sender confirms.
/// </summary>
public class GiveBadgeAction : IBotAction
{
    private readonly IRoomUserDataService _roomUserDataService;
    private readonly IBotDbContextFactory _dbContextFactory;

    public GiveBadgeAction(IRoomUserDataService roomUserDataService, IBotDbContextFactory dbContextFactory)
    {
        _roomUserDataService = roomUserDataService;
        _dbContextFactory = dbContextFactory;
    }

    public string Name => "give_badge";

    public string Description =>
        "Give one of this room's badges or tournament trophies to a user. Call badge_info first when unsure of " +
        "the badge's name.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "user": { "type": "string", "description": "Showdown username of who receives it" },
            "badge": { "type": "string", "description": "The badge's name or id" }
          },
          "required": ["user", "badge"]
        }
        """;

    public Rank RequiredRank => Rank.Driver;
    public bool RequiresConfirmation => true;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (context.IsPrivateMessage)
        {
            return "Badges are given in their room, not in private messages.";
        }

        var userId = arguments.ReadString("user").ToLowerAlphaNum();
        var query = arguments.ReadString("badge");
        if (userId.Length == 0 || query.Length == 0)
        {
            return "Missing the user or the badge.";
        }

        var badges = await RoomBadges.LoadAsync(_dbContextFactory, context.RoomId, cancellationToken);
        var badge = RoomBadges.Find(badges, query);
        if (badge == null)
        {
            return $"This room has no badge {query}: call badge_info for the list.";
        }

        if (RoomBadges.IsHeldBy(badge, userId))
        {
            return $"{userId} already holds {badge.Name}.";
        }

        await _roomUserDataService.GiveBadgeToUserAsync(context.RoomId, userId, badge.Id, cancellationToken);
        return $"{userId} received {badge.Name}.";
    }
}
