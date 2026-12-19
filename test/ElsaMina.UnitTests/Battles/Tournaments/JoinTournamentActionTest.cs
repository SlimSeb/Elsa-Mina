using System.Text.Json;
using ElsaMina.Battles.Tournaments;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Tournaments;

public class JoinTournamentActionTest
{
    private ITournamentPlayingService _tournamentPlayingService;
    private IContext _context;
    private JoinTournamentAction _action;

    [SetUp]
    public void SetUp()
    {
        _tournamentPlayingService = Substitute.For<ITournamentPlayingService>();
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns("room");
        _action = new JoinTournamentAction(_tournamentPlayingService);
    }

    [Test]
    [TestCase(TournamentJoinResult.Joining, "The bot is joining this room's tournament.")]
    [TestCase(TournamentJoinResult.NoTournament, "There is no tournament in this room.")]
    [TestCase(TournamentJoinResult.AlreadyJoined, "The bot is already in this room's tournament.")]
    [TestCase(TournamentJoinResult.AlreadyStarted, "This room's tournament already started: it cannot be joined.")]
    [TestCase(TournamentJoinResult.UnsupportedFormat, "The bot only plays tournaments in gen9randombattle.")]
    public async Task Test_ExecuteAsync_ShouldJoinTheRoomsTournament_AndSayHowItWent(TournamentJoinResult joinResult,
        string expectedResult)
    {
        // Arrange
        _tournamentPlayingService.Join("room").Returns(joinResult);

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo(expectedResult));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotJoinAnything_InPrivateMessages()
    {
        // Arrange
        _context.IsPrivateMessage.Returns(true);

        // Act
        await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        _tournamentPlayingService.DidNotReceiveWithAnyArgs().Join(default);
    }
}
