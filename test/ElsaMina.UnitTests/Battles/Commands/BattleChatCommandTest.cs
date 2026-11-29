using ElsaMina.Battles.Chat;
using ElsaMina.Battles.Commands;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Commands;

public class BattleChatCommandTest
{
    private IBattleChatService _battleChatService;
    private IContext _context;
    private BattleChatCommand _command;

    [SetUp]
    public void SetUp()
    {
        _battleChatService = Substitute.For<IBattleChatService>();
        _context = Substitute.For<IContext>();
        _command = new BattleChatCommand(_battleChatService);
    }

    [TestCase("on", true)]
    [TestCase(" OFF ", false)]
    public async Task Test_RunAsync_ShouldSetState_WhenArgumentGiven(string target, bool expected)
    {
        // Arrange
        _context.Target.Returns(target);
        _battleChatService.IsEnabled = !expected;

        // Act
        await _command.RunAsync(_context);

        // Assert
        Assert.That(_battleChatService.IsEnabled, Is.EqualTo(expected));
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public async Task Test_RunAsync_ShouldToggle_WhenNoArgument(bool initial, bool expected)
    {
        // Arrange
        _context.Target.Returns("");
        _battleChatService.IsEnabled = initial;

        // Act
        await _command.RunAsync(_context);

        // Assert
        Assert.That(_battleChatService.IsEnabled, Is.EqualTo(expected));
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotChangeState_WhenArgumentInvalid()
    {
        // Arrange
        _context.Target.Returns("maybe");

        // Act
        await _command.RunAsync(_context);

        // Assert
        Assert.That(_battleChatService.IsEnabled, Is.False);
        _context.Received(1).Reply(Arg.Is<string>(message => message.StartsWith("Usage")));
    }
}
