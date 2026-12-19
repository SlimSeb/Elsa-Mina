using System.Text.Json;
using ElsaMina.Battles;
using ElsaMina.Battles.Commands;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Commands;

public class StopLadderingActionTest
{
    private ILadderingService _ladderingService;
    private StopLadderingAction _action;

    [SetUp]
    public void SetUp()
    {
        _ladderingService = Substitute.For<ILadderingService>();
        _action = new StopLadderingAction(_ladderingService);
    }

    [Test]
    public void Test_IsWhitelistOnly_ShouldBeTrue()
    {
        // Assert
        Assert.That(((IBotAction)_action).IsWhitelistOnly, Is.True);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldStopLaddering_WhenTheBotIsLaddering()
    {
        // Arrange
        _ladderingService.IsLaddering.Returns(true);

        // Act
        var result = await _action.ExecuteAsync(Substitute.For<IContext>(), JsonElement.Parse("{}"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Laddering stopped"));
            _ladderingService.Received(1).Stop();
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheBotIsNotLaddering()
    {
        // Act
        var result = await _action.ExecuteAsync(Substitute.For<IContext>(), JsonElement.Parse("{}"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("The bot was not laddering."));
            _ladderingService.DidNotReceive().Stop();
        }
    }
}
