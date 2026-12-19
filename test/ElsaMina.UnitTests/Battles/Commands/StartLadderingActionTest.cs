using System.Text.Json;
using ElsaMina.Battles;
using ElsaMina.Battles.Commands;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Commands;

public class StartLadderingActionTest
{
    private ILadderingService _ladderingService;
    private IContext _context;
    private StartLadderingAction _action;

    [SetUp]
    public void SetUp()
    {
        _ladderingService = Substitute.For<ILadderingService>();
        _context = Substitute.For<IContext>();
        _action = new StartLadderingAction(_ladderingService);
    }

    [Test]
    public void Test_IsWhitelistOnly_ShouldBeTrue()
    {
        // Assert
        Assert.That(((IBotAction)_action).IsWhitelistOnly, Is.True);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldStartLaddering_WhenNoTargetIsGiven()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "Gen9RandomBattle" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Laddering started in gen9randombattle"));
            _ladderingService.Received(1).Start("gen9randombattle");
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldLadderUntilTheTarget_AndSaySoInTheRoom_WhenItIsReached()
    {
        // Arrange
        _ladderingService.StartUntil("gen9randombattle", 1500, Arg.Do<Action<int>>(onTargetReached =>
            onTargetReached(1503)));

        // Act
        var result = await _action.ExecuteAsync(_context,
            JsonElement.Parse("""{ "format": "gen9randombattle", "target_elo": 1500 }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Laddering started in gen9randombattle until the bot's Elo there reaches 1500."));
            _context.Received(1).Reply("Elo 1503 in gen9randombattle reached the target of 1500: laddering stopped.");
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotStartAnything_WhenTheFormatIsMissing()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Missing the format."));
            _ladderingService.DidNotReceiveWithAnyArgs().Start(default);
        }
    }
}
