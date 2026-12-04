using ElsaMina.Battles;
using ElsaMina.Battles.Strategies.GladionSearch;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// Where MctsEngine looks for its binary: the deployment ships it next to the bot and config.json names it relatively.
/// </summary>
public class MctsEngineConfigurationTest
{
    private static MctsEngine Engine(string path)
    {
        var configuration = Substitute.For<IBattlesConfiguration>();
        configuration.MctsEnginePath.Returns(path);
        return new MctsEngine(configuration);
    }

    [Test]
    public void Test_IsAvailable_ShouldFindARelativePathInTheBotsDirectory()
    {
        // Arrange: search_sim.js stands for the binary, copied to Search/ next to the bot like gladion-mcts
        using var engine = Engine(Path.Join("Search", "search_sim.js"));

        // Act & Assert
        Assert.That(engine.IsAvailable, Is.True);
    }

    [TestCase("")]
    [TestCase(null)]
    [TestCase("Search/missing-engine")]
    public void Test_IsAvailable_ShouldBeFalse_WhenTheBinaryIsNotConfiguredOrMissing(string path)
    {
        // Arrange
        using var engine = Engine(path);

        // Act & Assert
        Assert.That(engine.IsAvailable, Is.False);
    }
}
