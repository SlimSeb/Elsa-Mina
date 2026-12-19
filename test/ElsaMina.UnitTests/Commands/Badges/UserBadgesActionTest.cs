using System.Text.Json;
using ElsaMina.Commands.Badges;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Badges;

public class UserBadgesActionTest
{
    private IContext _context;
    private UserBadgesAction _action;

    [SetUp]
    public void SetUp()
    {
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns(BadgeActionsDatabase.ROOM_ID);
        _action = new UserBadgesAction(BadgeActionsDatabase.CreateFactory());
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListTheUsersBadges_InThisRoomOnly()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "user": "Alice" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("Badges of alice in this room (3): Gold Medal (badge), " +
                                       "Spring Cup I (tournament trophy), Spring Cup II (tournament trophy)"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheUserHoldsNone()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "user": "dave" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("dave holds no badge in this room."));
    }
}
