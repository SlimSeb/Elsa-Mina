using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;
using ElsaMina.DataAccess;

namespace ElsaMina.Commands.Badges;

/// <summary>
/// The room's badges a user holds, as their profile shows them.
/// </summary>
public class UserBadgesAction : IBotAction
{
    private readonly IBotDbContextFactory _dbContextFactory;

    public UserBadgesAction(IBotDbContextFactory dbContextFactory)
    {
        _dbContextFactory = dbContextFactory;
    }

    public string Name => "user_badges";

    public string Description => "List the badges and tournament trophies a user holds in this room.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "user": { "type": "string", "description": "Showdown username. For the user talking to you, give their name." }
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

        var badges = (await RoomBadges.LoadAsync(_dbContextFactory, context.RoomId, cancellationToken))
            .Where(badge => RoomBadges.IsHeldBy(badge, userId))
            .Select(badge => $"{badge.Name} ({RoomBadges.GetKind(badge)})")
            .ToList();
        return badges.Count == 0
            ? $"{userId} holds no badge in this room."
            : $"Badges of {userId} in this room ({badges.Count}): {string.Join(", ", badges)}";
    }
}
