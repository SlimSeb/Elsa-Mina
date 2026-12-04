using ElsaMina.Battles;
using ElsaMina.Battles.Commands;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Commands;

public class LadderBotsCommandTest
{
    private ILadderBotsService _ladderBotsService;
    private IContext _context;
    private LadderBotsCommand _command;

    [SetUp]
    public void SetUp()
    {
        _ladderBotsService = Substitute.For<ILadderBotsService>();
        _context = Substitute.For<IContext>();
        _command = new LadderBotsCommand(_ladderBotsService);
    }

    [TestCase("on", true)]
    [TestCase(" Allow ", true)]
    [TestCase("off", false)]
    [TestCase("block", false)]
    public async Task Test_RunAsync_ShouldSetTheSetting_WhenOnOrOff(string target, bool expected)
    {
        // Arrange
        _ladderBotsService.AreBotsAllowed.Returns(!expected);
        _context.Target.Returns(target);

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderBotsService.Received(1).SetBotsAllowed(expected);
        _context.Received(1).Reply(Arg.Is<string>(message =>
            message.StartsWith($"Ladder bots: {(expected ? "allowed" : "blocked")}")));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Test_RunAsync_ShouldSwitchTheSetting_WhenNoArgument(bool current)
    {
        // Arrange
        _ladderBotsService.AreBotsAllowed.Returns(current);
        _context.Target.Returns("");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderBotsService.Received(1).SetBotsAllowed(!current);
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotSwitch_WhenTheSettingIsUnknown()
    {
        // Arrange
        _ladderBotsService.AreBotsAllowed.Returns((bool?)null);
        _context.Target.Returns("");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderBotsService.DidNotReceive().SetBotsAllowed(Arg.Any<bool>());
        _context.Received(1).Reply(Arg.Is<string>(message => message.Contains("say on or off")));
    }

    [Test]
    public async Task Test_RunAsync_ShouldOnlyShowTheSetting_WhenStatus()
    {
        // Arrange
        _ladderBotsService.AreBotsAllowed.Returns(false);
        _context.Target.Returns("status");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderBotsService.DidNotReceive().SetBotsAllowed(Arg.Any<bool>());
        _context.Received(1).Reply("Ladder bots: blocked.");
    }

    [Test]
    public async Task Test_RunAsync_ShouldShowUsage_WhenArgumentIsUnknown()
    {
        // Arrange
        _ladderBotsService.AreBotsAllowed.Returns(true);
        _context.Target.Returns("maybe");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderBotsService.DidNotReceive().SetBotsAllowed(Arg.Any<bool>());
        _context.Received(1).Reply(Arg.Is<string>(message => message.StartsWith("Usage: ladderbots")));
    }
}
