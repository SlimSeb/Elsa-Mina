using System.Text.Json;
using ElsaMina.Commands.Badges.HallOfFame;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Badges.HallOfFame;

public class HallOfFameActionTest
{
    private IContext _context;

    [SetUp]
    public void SetUp()
    {
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns(BadgeActionsDatabase.ROOM_ID);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRankThePlayers_ByTrophiesThenSoloOnes()
    {
        // Arrange
        var action = new HallOfFameAction(BadgeActionsDatabase.CreateFactory());

        // Act
        var result = await action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("Hall of fame of this room (2 players):\n" +
                                       "#1 Alice: 2 trophies (2 solo, 0 team): Spring Cup I, Spring Cup II\n" +
                                       "#2 Carol: 2 trophies (1 solo, 1 team): Spring Cup I, Team Cup"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheRoomHasNoTrophies()
    {
        // Arrange
        var action = new HallOfFameAction(BadgeActionsDatabase.CreateFactory(isEmpty: true));

        // Act
        var result = await action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("This room has no tournament trophies."));
    }
}
