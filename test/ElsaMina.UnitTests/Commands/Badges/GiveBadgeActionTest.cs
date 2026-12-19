using System.Text.Json;
using ElsaMina.Commands.Badges;
using ElsaMina.Commands.Users.RoomUserData;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Badges;

public class GiveBadgeActionTest
{
    private IRoomUserDataService _roomUserDataService;
    private IContext _context;
    private GiveBadgeAction _action;

    [SetUp]
    public void SetUp()
    {
        _roomUserDataService = Substitute.For<IRoomUserDataService>();
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns(BadgeActionsDatabase.ROOM_ID);
        _action = new GiveBadgeAction(_roomUserDataService, BadgeActionsDatabase.CreateFactory());
    }

    [Test]
    public void Test_Properties_ShouldNeedDriverRankAndConfirmation()
    {
        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_action.RequiredRank, Is.EqualTo(Rank.Driver));
            Assert.That(_action.RequiresConfirmation, Is.True);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldGiveTheBadge_WhenFoundByItsName()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("Dave", "Team Cup"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("dave received Team Cup."));
            await _roomUserDataService.Received(1).GiveBadgeToUserAsync(BadgeActionsDatabase.ROOM_ID, "dave",
                "teamcup", Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotGiveTheBadgeAgain_WhenTheUserHoldsIt()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("bob", "goldmedal"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("bob already holds Gold Medal."));
            await _roomUserDataService.DidNotReceiveWithAnyArgs().GiveBadgeToUserAsync(default, default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotGiveAnything_WhenTheRoomHasNoSuchBadge()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("bob", "Silver Medal"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("This room has no badge Silver Medal: call badge_info for the list."));
            await _roomUserDataService.DidNotReceiveWithAnyArgs().GiveBadgeToUserAsync(default, default, default);
        }
    }

    private static JsonElement Arguments(string user, string badge) =>
        JsonElement.Parse($$"""{ "user": "{{user}}", "badge": "{{badge}}" }""");
}
