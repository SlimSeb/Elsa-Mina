using ElsaMina.Commands.Ai.Chat;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Ai.Chat;

public class ConfirmActionCommandTest
{
    private IBotActionRunner _botActionRunner;
    private IContext _context;
    private ConfirmActionCommand _command;

    [SetUp]
    public void SetUp()
    {
        _botActionRunner = Substitute.For<IBotActionRunner>();
        _context = Substitute.For<IContext>();
        _command = new ConfirmActionCommand(_botActionRunner);
    }

    [Test]
    public async Task Test_RunAsync_ShouldRunThePendingAction_AndReplyItsResult()
    {
        // Arrange
        _botActionRunner.ConfirmAsync(_context, Arg.Any<CancellationToken>()).Returns("Tournament created");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _context.Received(1).ReplyLocalizedMessage("confirm_action_done", "Tournament created");
    }

    [Test]
    public async Task Test_RunAsync_ShouldReplyTheResultOnOneLine_WhenItHasLineBreaks()
    {
        // Arrange
        _botActionRunner.ConfirmAsync(_context, Arg.Any<CancellationToken>())
            .Returns("Tournament created\n/declare Maintenance");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _context.Received(1).ReplyLocalizedMessage("confirm_action_done", "Tournament created /declare Maintenance");
    }

    [Test]
    public async Task Test_RunAsync_ShouldSaySo_WhenNothingIsPending()
    {
        // Arrange
        _botActionRunner.ConfirmAsync(_context, Arg.Any<CancellationToken>()).Returns((string)null);

        // Act
        await _command.RunAsync(_context);

        // Assert
        _context.Received(1).ReplyLocalizedMessage("confirm_action_nothing_pending");
    }
}
