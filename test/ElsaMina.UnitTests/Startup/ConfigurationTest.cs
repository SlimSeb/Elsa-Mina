using ElsaMina.Console.Startup;

namespace ElsaMina.UnitTests.Startup;

[TestFixture]
public class ConfigurationTest
{
    private static readonly string[] ShowdownRooms = ["botdevelopment"];

    [Test]
    public void Test_UseArena_ShouldConnectToTheArenaAsTheBot_WithNoRooms()
    {
        // Arrange
        var configuration = new Configuration
        {
            IsArena = true,
            Host = "sim3.psim.us",
            Port = "8000",
            Rooms = ShowdownRooms,
            Avatar = "lusamine"
        };

        // Act
        configuration.UseArena("Gladion v1.1", "pka_token");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(configuration.Host, Is.EqualTo("pkmn.bot"));
            Assert.That(configuration.Port, Is.EqualTo("443"));
            Assert.That(configuration.Name, Is.EqualTo("Gladion v1.1"));
            Assert.That(configuration.Password, Is.EqualTo("pka_token"));
            Assert.That(configuration.Rooms, Is.Empty);
            Assert.That(configuration.RoomBlacklist, Is.Empty);
            Assert.That(configuration.Whitelist, Is.Empty);
            Assert.That(configuration.Avatar, Is.Empty);
            Assert.That(configuration.Trigger, Is.Not.Empty);
            Assert.That(configuration.DefaultLocaleCode, Is.Not.Empty);
        }
    }

    [TestCase(null, "pka_token")]
    [TestCase("Gladion v1.1", null)]
    [TestCase("Gladion v1.1", " ")]
    public void Test_UseArena_ShouldThrow_WhenNameOrTokenIsMissing(string name, string token)
    {
        // Arrange
        var configuration = new Configuration { IsArena = true };

        // Act & Assert
        Assert.That(() => configuration.UseArena(name, token), Throws.InvalidOperationException);
    }
}
