using System.Text.Json;
using ElsaMina.Commands.Badges;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Badges;

public class BadgeInfoActionTest
{
    private IContext _context;

    [SetUp]
    public void SetUp()
    {
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns(BadgeActionsDatabase.ROOM_ID);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListTheRoomBadges_WhenNoBadgeIsGiven()
    {
        // Arrange
        var action = new BadgeInfoAction(BadgeActionsDatabase.CreateFactory());

        // Act
        var result = await action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("Badges of this room (4): Gold Medal (badge, 2 holders), " +
                                       "Spring Cup I (tournament trophy, 2 holders), " +
                                       "Spring Cup II (tournament trophy, 1 holders), " +
                                       "Team Cup (team tournament trophy, 1 holders)"));
    }

    [Test]
    [TestCase("Spring Cup II")]
    [TestCase("springcupii")]
    public async Task Test_ExecuteAsync_ShouldDescribeTheBadge_WhenGivenItsNameOrId(string badge)
    {
        // Arrange
        var action = new BadgeInfoAction(BadgeActionsDatabase.CreateFactory());

        // Act
        var result = await action.ExecuteAsync(_context, Badge(badge));

        // Assert
        Assert.That(result,
            Is.EqualTo("Spring Cup II (id springcupii): a tournament trophy of this room, held by 1 users."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheBadgeIsAnotherRooms()
    {
        // Arrange
        var action = new BadgeInfoAction(BadgeActionsDatabase.CreateFactory());

        // Act
        var result = await action.ExecuteAsync(_context, Badge("Silver Medal"));

        // Assert
        Assert.That(result, Does.StartWith("This room has no badge Silver Medal"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheRoomHasNoBadges()
    {
        // Arrange
        var action = new BadgeInfoAction(BadgeActionsDatabase.CreateFactory(isEmpty: true));

        // Act
        var result = await action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("This room has no badges."));
    }

    private static JsonElement Badge(string badge) => JsonElement.Parse($$"""{ "badge": "{{badge}}" }""");
}
