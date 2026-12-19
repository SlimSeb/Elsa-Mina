using System.Text.Json;
using ElsaMina.Battles;
using ElsaMina.Battles.Commands;
using ElsaMina.Core.Contexts;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Commands;

public class BotBattleStatusActionTest
{
    [Test]
    public async Task Test_ExecuteAsync_ShouldGiveTheBattleStatus_WithoutWhereTheReplaysAreSaved()
    {
        // Arrange
        var battleStatusReporter = Substitute.For<IBattleStatusReporter>();
        battleStatusReporter.DescribeAsync(false, Arg.Any<CancellationToken>())
            .Returns(["Strategy:    gladionv1-22m", "Laddering:   off"]);
        var action = new BotBattleStatusAction(battleStatusReporter);

        // Act
        var result = await action.ExecuteAsync(Substitute.For<IContext>(), JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("The bot's battle status:\nStrategy:    gladionv1-22m\nLaddering:   off"));
    }
}
