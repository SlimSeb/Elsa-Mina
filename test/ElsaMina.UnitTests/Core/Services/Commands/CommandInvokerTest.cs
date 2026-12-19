using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Services.Commands;

public class CommandInvokerTest
{
    private IContextFactory _contextFactory;
    private ICommandExecutor _commandExecutor;
    private IContext _context;
    private IContext _commandContext;
    private CommandInvoker _commandInvoker;

    [SetUp]
    public void SetUp()
    {
        _contextFactory = Substitute.For<IContextFactory>();
        _commandExecutor = Substitute.For<ICommandExecutor>();
        _context = Substitute.For<IContext>();
        _commandContext = Substitute.For<IContext>();
        _contextFactory.CreateCommandContext(_context, "timer", "10min").Returns(_commandContext);
        _commandInvoker = new CommandInvoker(_contextFactory, _commandExecutor);
    }

    [Test]
    public async Task Test_TryInvokeAsync_ShouldRunTheCommandAsTheSender_WhenTheyMayRunIt()
    {
        // Arrange
        _commandExecutor.CanExecute("timer", _commandContext).Returns(true);

        // Act
        var isInvoked = await _commandInvoker.TryInvokeAsync(_context, "timer", "10min");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(isInvoked, Is.True);
            await _commandExecutor.Received(1).TryExecuteCommandAsync("timer", _commandContext,
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_TryInvokeAsync_ShouldNotRunTheCommand_WhenTheSenderMayNotRunIt()
    {
        // Arrange
        _commandExecutor.CanExecute("timer", _commandContext).Returns(false);

        // Act
        var isInvoked = await _commandInvoker.TryInvokeAsync(_context, "timer", "10min");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(isInvoked, Is.False);
            await _commandExecutor.DidNotReceiveWithAnyArgs().TryExecuteCommandAsync(default, default);
        }
    }

    [Test]
    public async Task Test_TryInvokeAsync_ShouldNotRunTheCommand_WhenTheRoomIsGone()
    {
        // Arrange
        _contextFactory.CreateCommandContext(_context, "timer", "10min").Returns((IContext)null);

        // Act
        var isInvoked = await _commandInvoker.TryInvokeAsync(_context, "timer", "10min");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(isInvoked, Is.False);
            await _commandExecutor.DidNotReceiveWithAnyArgs().TryExecuteCommandAsync(default, default);
        }
    }
}
