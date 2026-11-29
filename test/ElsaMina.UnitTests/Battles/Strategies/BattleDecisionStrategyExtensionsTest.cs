using ElsaMina.Battles.Strategies;

namespace ElsaMina.UnitTests.Battles.Strategies;

[TestFixture]
public class BattleDecisionStrategyExtensionsTest
{
    [TestCase(BattleDecisionStrategy.DamageCalc, "damagecalc")]
    [TestCase(BattleDecisionStrategy.GladionV1_22M, "gladionv1-22m")]
    [TestCase(BattleDecisionStrategy.GladionV1_22M_Search, "gladionv1-22m+search")]
    [TestCase(BattleDecisionStrategy.GladionV1_1_22M, "gladionv1.1-22m")]
    [TestCase(BattleDecisionStrategy.GladionV1_1_22M_Search, "gladionv1.1-22m+search")]
    public void Test_GetName_ShouldSeparateTheSizeWithADash(BattleDecisionStrategy strategy,
        string expectedName)
    {
        // Act
        var name = strategy.GetName();

        // Assert
        Assert.That(name, Is.EqualTo(expectedName));
    }

    [Test]
    public void Test_WithSearch_ShouldGiveTheModelsSearchVariant()
    {
        // Act & Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(BattleDecisionStrategy.GladionV1_22M.WithSearch(),
                Is.EqualTo(BattleDecisionStrategy.GladionV1_22M_Search));
            Assert.That(BattleDecisionStrategy.GladionV1_22M_Search.IsSearch(), Is.True);
            Assert.That(BattleDecisionStrategy.GladionV1_22M.IsSearch(), Is.False);
            Assert.That(BattleDecisionStrategy.GladionV1_1_22M.WithSearch(),
                Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_Search));
        }
    }

    [TestCase(BattleDecisionStrategy.DamageCalc)]
    [TestCase(BattleDecisionStrategy.GladionV1_22M_Search)]
    [TestCase(BattleDecisionStrategy.GladionV1_1_22M_Search)]
    public void Test_WithSearch_ShouldBeNull_WhenTheStrategyHasNoSearchVariant(BattleDecisionStrategy strategy)
    {
        // Act & Assert
        Assert.That(strategy.WithSearch(), Is.Null);
    }

    [Test]
    public void Test_WithSearch_ShouldExistForEveryModel()
    {
        // Arrange
        var models = Enum.GetValues<BattleDecisionStrategy>()
            .Where(strategy => strategy != BattleDecisionStrategy.DamageCalc && !strategy.IsSearch());

        // Act & Assert: BattlesModule registers each model's search variant from this value
        Assert.That(models.Where(model => model.WithSearch() == null), Is.Empty);
    }
}
