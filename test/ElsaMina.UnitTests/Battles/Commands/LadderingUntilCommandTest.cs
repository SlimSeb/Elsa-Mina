using ElsaMina.Battles;
using ElsaMina.Battles.Commands;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Commands;

[TestFixture]
public class LadderingUntilCommandTest
{
    private ILadderingService _ladderingService;
    private IContext _context;
    private LadderingUntilCommand _command;

    [SetUp]
    public void SetUp()
    {
        _ladderingService = Substitute.For<ILadderingService>();
        _context = Substitute.For<IContext>();
        _command = new LadderingUntilCommand(_ladderingService);
    }

    [Test]
    public async Task Test_RunAsync_ShouldLadderUntilTarget_WhenEloAndFormatGiven()
    {
        // Arrange
        _context.Target.Returns(" 2200 , gen9randombattle ");

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderingService.Received(1).StartUntil("gen9randombattle", 2200, Arg.Any<Action<int>>());
        _context.Received(1).Reply(Arg.Is<string>(message =>
            message.Contains("gen9randombattle") && message.Contains("2200")));
    }

    [Test]
    public async Task Test_RunAsync_ShouldTellEloReached_WhenTargetIsReached()
    {
        // Arrange
        _context.Target.Returns("2200, gen9randombattle");
        Action<int> onTargetReached = null;
        _ladderingService.StartUntil(Arg.Any<string>(), Arg.Any<int>(), Arg.Do<Action<int>>(action =>
            onTargetReached = action));
        await _command.RunAsync(_context);

        // Act
        onTargetReached(2213);

        // Assert
        _context.Received(1).Reply("Elo 2213 in gen9randombattle reached the target of 2200: laddering stopped.");
    }

    [TestCase("")]
    [TestCase("gen9randombattle")]
    [TestCase("2200")]
    [TestCase("2200,")]
    [TestCase("gen9randombattle, 2200")]
    [TestCase("-5, gen9randombattle")]
    [TestCase("0, gen9randombattle")]
    public async Task Test_RunAsync_ShouldShowUsage_WhenArgumentsAreInvalid(string target)
    {
        // Arrange
        _context.Target.Returns(target);

        // Act
        await _command.RunAsync(_context);

        // Assert
        _ladderingService.DidNotReceiveWithAnyArgs().StartUntil(default, default, default);
        _context.Received(1).Reply(Arg.Is<string>(message => message.StartsWith("Usage:")));
    }
}
