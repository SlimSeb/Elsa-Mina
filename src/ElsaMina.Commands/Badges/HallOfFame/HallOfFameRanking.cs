using ElsaMina.DataAccess.Models;

namespace ElsaMina.Commands.Badges.HallOfFame;

public static class HallOfFameRanking
{
    /// <summary>
    /// The players holding <paramref name="trophies"/>, most trophies first, then most solo ones, then most team
    /// ones. Each record lists its trophies in the order given.
    /// </summary>
    public static PlayerRecord[] Rank(IEnumerable<Badge> trophies)
    {
        var playerRecords = new Dictionary<string, PlayerRecord>();
        foreach (var trophy in trophies)
        {
            foreach (var badgeHolding in trophy.BadgeHolders)
            {
                if (!playerRecords.TryGetValue(badgeHolding.UserId, out var record))
                {
                    record = new PlayerRecord
                    {
                        UserId = badgeHolding.UserId,
                        UserName = badgeHolding.RoomUser?.User?.UserName ?? badgeHolding.UserId,
                        Badges = [],
                        Total = 0,
                        Solo = 0,
                        Team = 0
                    };
                }

                record.Badges.Add(trophy);
                record.Total += 1;
                if (!trophy.IsTeamTournament)
                {
                    record.Solo += 1;
                }
                else
                {
                    record.Team += 1;
                }

                playerRecords[badgeHolding.UserId] = record;
            }
        }

        return playerRecords.Values
            .OrderByDescending(record => record.Total)
            .ThenByDescending(record => record.Solo)
            .ThenByDescending(record => record.Team)
            .ToArray();
    }
}
