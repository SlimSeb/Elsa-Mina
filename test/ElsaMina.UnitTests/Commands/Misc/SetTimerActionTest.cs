using System.Text.Json;
using ElsaMina.Commands.Misc;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Misc;

public class SetTimerActionTest
{
    private ICommandInvoker _commandInvoker;
    private IContext _context;
    private SetTimerAction _action;

    [SetUp]
    public void SetUp()
    {
        _commandInvoker = Substitute.For<ICommandInvoker>();
        _context = Substitute.For<IContext>();
        _action = new SetTimerAction(_commandInvoker);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRunTheTimerCommand_AsTheSender()
    {
        // Arrange
        _commandInvoker.TryInvokeAsync(_context, "timer", "1h 30min", Arg.Any<CancellationToken>()).Returns(true);

        // Act
        var result = await _action.ExecuteAsync(_context, Duration("1h 30min"));

        // Assert
        Assert.That(result, Is.EqualTo("Timer started for 01:30:00: the bot pings the user when it ends."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotRunTheTimerCommand_WhenTheDurationCannotBeRead()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Duration("soon"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Could not read the duration \"soon\""));
            await _commandInvoker.DidNotReceiveWithAnyArgs().TryInvokeAsync(default, default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheSenderMayNotStartATimer()
    {
        // Arrange
        _commandInvoker.TryInvokeAsync(_context, "timer", "10min", Arg.Any<CancellationToken>()).Returns(false);

        // Act
        var result = await _action.ExecuteAsync(_context, Duration("10min"));

        // Assert
        Assert.That(result, Is.EqualTo("This user may not start a timer here."));
    }

    private static JsonElement Duration(string duration)
    {
        return JsonElement.Parse($$"""{ "duration": "{{duration}}" }""");
    }
}
