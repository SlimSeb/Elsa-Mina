using System.Text.Json;
using ElsaMina.Commands.Tournaments;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Formats;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Tournaments;

public class CreateTournamentActionTest
{
    private static readonly string[] FORMATS = ["[Gen 9] OU", "[Gen 9] Monotype"];

    private IFormatsManager _formatsManager;
    private IContext _context;
    private CreateTournamentAction _action;

    [SetUp]
    public void SetUp()
    {
        _formatsManager = Substitute.For<IFormatsManager>();
        _formatsManager.Formats.Returns(FORMATS);
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns("tours");
        _action = new CreateTournamentAction(_formatsManager);
    }

    [Test]
    public void Test_Properties_ShouldBeForStaff_AndWaitForConfirmation()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_action.RequiredRank, Is.EqualTo(Rank.Driver));
            Assert.That(_action.RequiresConfirmation, Is.True);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldCreateTheTournamentWithItsSettings()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""
            { "format": "Gen 9 Monotype", "type": "roundrobin", "player_cap": 32, "autostart_minutes": 5,
              "autodq_minutes": 2, "name": "Monday Mono" }
            """));

        // Assert
        Received.InOrder(() =>
        {
            _context.SendMessageIn("tours", "/tour create gen9monotype, roundrobin, 32");
            _context.SendMessageIn("tours", "/tour autostart 5");
            _context.SendMessageIn("tours", "/tour autodq 2");
            _context.SendMessageIn("tours", "/tour name Monday Mono");
        });
        Assert.That(result, Does.StartWith("The roundrobin gen9monotype tournament was created"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldCreateAnEliminationTournament_WhenOnlyTheFormatIsGiven()
    {
        // Act
        await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen9ou" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            _context.Received(1).SendMessageIn("tours", "/tour create gen9ou, elimination");
            _context.ReceivedWithAnyArgs(1).SendMessageIn(default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldStripLineBreaksAndPipes_FromTheName()
    {
        // Act
        await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "format": "gen9ou", "name": "Cup\n/declare hi|x" }"""));

        // Assert
        _context.Received(1).SendMessageIn("tours", "/tour name Cup/declare hix");
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotCreateAnything_WhenTheFormatDoesNotExist()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen9pikachucup" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("There is no format gen9pikachucup on the server."));
            _context.DidNotReceiveWithAnyArgs().SendMessageIn(default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotCreateAnything_InPrivateMessages()
    {
        // Arrange
        _context.IsPrivateMessage.Returns(true);

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen9ou" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Tournaments can only be created in a room."));
            _context.DidNotReceiveWithAnyArgs().SendMessageIn(default, default);
        }
    }
}
