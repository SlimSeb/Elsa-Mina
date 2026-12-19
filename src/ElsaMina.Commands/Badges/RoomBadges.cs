using ElsaMina.Core.Utils;
using ElsaMina.DataAccess;
using ElsaMina.DataAccess.Models;
using Microsoft.EntityFrameworkCore;

namespace ElsaMina.Commands.Badges;

/// <summary>
/// What the badge actions share: a room's badges with their holders, and a badge found by what the model calls it.
/// </summary>
public static class RoomBadges
{
    public static async Task<Badge[]> LoadAsync(IBotDbContextFactory dbContextFactory, string roomId,
        CancellationToken cancellationToken = default)
    {
        await using var dbContext = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        return (await dbContext.Badges
                .Include(badge => badge.BadgeHolders)
                .ThenInclude(badgeHolding => badgeHolding.RoomUser.User)
                .Where(badge => badge.RoomId == roomId)
                .AsNoTracking()
                .ToArrayAsync(cancellationToken))
            .OrderBy(badge => badge.Name, RomanNumeralSuffixComparer.INSTANCE)
            .ToArray();
    }

    /// <summary>
    /// By id or by name: the model may give either.
    /// </summary>
    public static Badge Find(IReadOnlyCollection<Badge> badges, string badge)
    {
        var id = badge.ToLowerAlphaNum();
        if (id.Length == 0)
        {
            return null;
        }

        return badges.FirstOrDefault(candidate => candidate.Id == id)
               ?? badges.FirstOrDefault(candidate => candidate.Name?.ToLowerAlphaNum() == id);
    }

    public static bool IsHeldBy(Badge badge, string userId) =>
        badge.BadgeHolders.Any(badgeHolding => badgeHolding.UserId == userId);

    public static string GetHolderName(BadgeHolding badgeHolding) =>
        badgeHolding.RoomUser?.User?.UserName ?? badgeHolding.UserId;

    public static string GetKind(Badge badge)
    {
        if (!badge.IsTrophy)
        {
            return "badge";
        }

        return badge.IsTeamTournament ? "team tournament trophy" : "tournament trophy";
    }
}
