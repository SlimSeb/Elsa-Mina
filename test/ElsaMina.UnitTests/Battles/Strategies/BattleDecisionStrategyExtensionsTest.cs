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
    [TestCase(BattleDecisionStrategy.GladionV1_22M_DeepSearch, "gladionv1-22m+deep")]
    [TestCase(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch, "gladionv1.1-22m+deep")]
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

    [Test]
    public void Test_WithDeepSearch_ShouldGiveTheModelsDeepSearchVariant()
    {
        // Act & Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(BattleDecisionStrategy.GladionV1_1_22M.WithDeepSearch(),
                Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch));
            Assert.That(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch.IsSearch(), Is.True);
            Assert.That(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch.IsDeepSearch(), Is.True);
            Assert.That(BattleDecisionStrategy.GladionV1_1_22M_Search.IsDeepSearch(), Is.False);
            Assert.That(BattleDecisionStrategy.GladionV1_1_22M.IsDeepSearch(), Is.False);
        }
    }

    [TestCase(BattleDecisionStrategy.DamageCalc)]
    [TestCase(BattleDecisionStrategy.GladionV1_22M_Search)]
    [TestCase(BattleDecisionStrategy.GladionV1_1_22M_Search)]
    [TestCase(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch)]
    public void Test_WithSearch_ShouldBeNull_WhenTheStrategyHasNoSearchVariant(BattleDecisionStrategy strategy)
    {
        // Act & Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(strategy.WithSearch(), Is.Null);
            Assert.That(strategy.WithDeepSearch(), Is.Null);
        }
    }

    [Test]
    public void Test_WithSearch_ShouldExistForEveryModel()
    {
        // Arrange
        var models = Enum.GetValues<BattleDecisionStrategy>()
            .Where(strategy => strategy != BattleDecisionStrategy.DamageCalc && !strategy.IsSearch());

        // Act & Assert: BattlesModule registers each model's search variants from this value
        Assert.That(models.Where(model => model.WithSearch() == null || model.WithDeepSearch() == null), Is.Empty);
    }
}
