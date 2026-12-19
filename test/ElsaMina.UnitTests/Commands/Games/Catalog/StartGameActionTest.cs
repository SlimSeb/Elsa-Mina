using System.Text.Json;
using ElsaMina.Commands.Arcade.Events;
using ElsaMina.Commands.Games.Catalog;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.Catalog;

public class StartGameActionTest
{
    private ICommandInvoker _commandInvoker;
    private IArcadeEventsService _arcadeEventsService;
    private IContext _context;
    private StartGameAction _action;

    [SetUp]
    public void SetUp()
    {
        _commandInvoker = Substitute.For<ICommandInvoker>();
        _commandInvoker.TryInvokeAsync(Arg.Any<IContext>(), Arg.Any<string>(), Arg.Any<string>(),
            Arg.Any<CancellationToken>()).Returns(true);
        _arcadeEventsService = Substitute.For<IArcadeEventsService>();
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns("arcade");
        _context.GetString(Arg.Any<string>()).Returns("Connect Four");
        _action = new StartGameAction(_commandInvoker, _arcadeEventsService);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRunTheGameStartCommand_AsTheSender()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Game("connectfour"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Connect Four was started: its board or announcement is in the chat."));
            await _commandInvoker.Received(1).TryInvokeAsync(_context, "connectfour", string.Empty,
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheSenderMayNotStartTheGame()
    {
        // Arrange
        _commandInvoker.TryInvokeAsync(_context, "connectfour", string.Empty, Arg.Any<CancellationToken>())
            .Returns(false);

        // Act
        var result = await _action.ExecuteAsync(_context, Game("connectfour"));

        // Assert
        Assert.That(result, Is.EqualTo("This user may not start Connect Four here (it needs rank Voiced or higher)."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotStartTheGame_WhenGamesAreMutedInTheRoom()
    {
        // Arrange
        _arcadeEventsService.AreGamesMuted("arcade").Returns(true);

        // Act
        var result = await _action.ExecuteAsync(_context, Game("connectfour"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("arcade event"));
            await _commandInvoker.DidNotReceiveWithAnyArgs().TryInvokeAsync(default, default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotStartTheGame_WhenItCannotBePlayedInPrivateMessages()
    {
        // Arrange
        _context.IsPrivateMessage.Returns(true);

        // Act
        var result = await _action.ExecuteAsync(_context, Game("connectfour"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Connect Four cannot be played in private messages."));
            await _commandInvoker.DidNotReceiveWithAnyArgs().TryInvokeAsync(default, default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotRunAnything_WhenTheGameIsUnknown()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Game("kill"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("There is no game kill: call list_games."));
            await _commandInvoker.DidNotReceiveWithAnyArgs().TryInvokeAsync(default, default, default);
        }
    }

    private static JsonElement Game(string game)
    {
        return JsonElement.Parse($$"""{ "game": "{{game}}" }""");
    }
}
