using ElsaMina.DataAccess;
using ElsaMina.DataAccess.Models;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Badges;

/// <summary>
/// An in-memory database for the badge actions. In room1: the badge Gold Medal, held by alice and bob; the trophies
/// Spring Cup I (alice, carol) and Spring Cup II (alice); the team trophy Team Cup (carol). In room2: the badge
/// Silver Medal, held by alice. Users are saved with their names capitalized (Alice).
/// </summary>
public static class BadgeActionsDatabase
{
    public const string ROOM_ID = "room1";

    private static readonly string[] USER_IDS = ["alice", "bob", "carol"];

    public static IBotDbContextFactory CreateFactory(bool isEmpty = false)
    {
        var options = new DbContextOptionsBuilder<BotDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        if (!isEmpty)
        {
            Seed(options);
        }

        var dbContextFactory = Substitute.For<IBotDbContextFactory>();
        dbContextFactory.CreateDbContextAsync(Arg.Any<CancellationToken>()).Returns(_ => new BotDbContext(options));
        return dbContextFactory;
    }

    private static void Seed(DbContextOptions<BotDbContext> options)
    {
        using var dbContext = new BotDbContext(options);
        // Holdings of users the database does not know are not loaded: the bot saves the user before
        var users = USER_IDS.ToDictionary(userId => userId,
            userId => new SavedUser { UserId = userId, UserName = Capitalize(userId) });
        dbContext.RoomUsers.AddRange(
            new RoomUser { Id = "alice", RoomId = ROOM_ID, User = users["alice"] },
            new RoomUser { Id = "bob", RoomId = ROOM_ID, User = users["bob"] },
            new RoomUser { Id = "carol", RoomId = ROOM_ID, User = users["carol"] },
            new RoomUser { Id = "alice", RoomId = "room2", User = users["alice"] });
        dbContext.Badges.AddRange(
            CreateBadge("goldmedal", "Gold Medal", ROOM_ID, isTrophy: false, isTeamTournament: false, "alice", "bob"),
            CreateBadge("springcupii", "Spring Cup II", ROOM_ID, isTrophy: true, isTeamTournament: false, "alice"),
            CreateBadge("springcupi", "Spring Cup I", ROOM_ID, isTrophy: true, isTeamTournament: false, "alice",
                "carol"),
            CreateBadge("teamcup", "Team Cup", ROOM_ID, isTrophy: true, isTeamTournament: true, "carol"),
            CreateBadge("silvermedal", "Silver Medal", "room2", isTrophy: false, isTeamTournament: false, "alice"));
        dbContext.SaveChanges();
    }

    private static string Capitalize(string userId) => char.ToUpperInvariant(userId[0]) + userId[1..];

    private static Badge CreateBadge(string id, string name, string roomId, bool isTrophy, bool isTeamTournament,
        params string[] holderIds)
    {
        var badge = new Badge
        {
            Id = id, Name = name, RoomId = roomId, IsTrophy = isTrophy, IsTeamTournament = isTeamTournament
        };
        foreach (var holderId in holderIds)
        {
            badge.BadgeHolders.Add(new BadgeHolding { BadgeId = id, RoomId = roomId, UserId = holderId });
        }

        return badge;
    }
}
