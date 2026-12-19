using System.Text.Json;
using ElsaMina.Battles.Tournaments;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Tournaments;

public class LeaveTournamentActionTest
{
    [Test]
    [TestCase(true, "The bot is leaving this room's tournament.")]
    [TestCase(false, "The bot is not in this room's tournament.")]
    public async Task Test_ExecuteAsync_ShouldLeaveTheRoomsTournament_AndSayHowItWent(bool isLeaving,
        string expectedResult)
    {
        // Arrange
        var tournamentPlayingService = Substitute.For<ITournamentPlayingService>();
        tournamentPlayingService.Leave("room").Returns(isLeaving);
        var context = Substitute.For<IContext>();
        context.RoomId.Returns("room");
        var action = new LeaveTournamentAction(tournamentPlayingService);

        // Act
        var result = await action.ExecuteAsync(context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo(expectedResult));
    }
}
