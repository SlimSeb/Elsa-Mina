using ElsaMina.Core.Services.Commands;

namespace ElsaMina.UnitTests.Core.Services.Commands;

public class CommandCategoriesTest
{
    [TestCase("ElsaMina.Commands.Games.Wordle", "Games")]
    [TestCase("ElsaMina.Commands.Misc", "Misc")]
    [TestCase("ElsaMina.Commands", "")]
    [TestCase("ElsaMina.Battles.Challenges", "Battles")]
    [TestCase("ElsaMina.Core.Services.BotActions", "")]
    [TestCase("Castle.Proxies", "")]
    [TestCase(null, "")]
    public void Test_FromNamespace_ShouldReturnTheFeature(string namespaceName, string expected)
    {
        // Act
        var category = CommandCategories.FromNamespace(namespaceName);

        // Assert
        Assert.That(category, Is.EqualTo(expected));
    }
}
