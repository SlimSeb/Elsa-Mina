using System.Text.Json;
using ElsaMina.Commands.Badges;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Badges;

public class BadgeHoldersActionTest
{
    private IContext _context;
    private BadgeHoldersAction _action;

    [SetUp]
    public void SetUp()
    {
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns(BadgeActionsDatabase.ROOM_ID);
        _action = new BadgeHoldersAction(BadgeActionsDatabase.CreateFactory());
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListTheHolders_WithTheirSavedNames()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Badge("gold medal"));

        // Assert
        Assert.That(result, Is.EqualTo("Holders of Gold Medal (2): Alice, Bob"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheRoomHasNoSuchBadge()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Badge("Bronze Medal"));

        // Assert
        Assert.That(result, Is.EqualTo("This room has no badge Bronze Medal: call badge_info for the list."));
    }

    private static JsonElement Badge(string badge) => JsonElement.Parse($$"""{ "badge": "{{badge}}" }""");
}
