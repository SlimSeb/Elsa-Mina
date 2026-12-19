using System.Text.Json;
using ElsaMina.Core.Services.BotActions;

namespace ElsaMina.UnitTests.Core.Services.BotActions;

public class BotActionArgumentsTest
{
    [TestCase("""{ "name": "  Garchomp " }""", "Garchomp")]
    [TestCase("""{ "name": 12 }""", "")]
    [TestCase("""{ "name": null }""", "")]
    [TestCase("{}", "")]
    [TestCase("[]", "")]
    public void Test_ReadString_ShouldReturnTheTrimmedString_OrEmpty(string json, string expected)
    {
        // Act
        var value = JsonElement.Parse(json).ReadString("name");

        // Assert
        Assert.That(value, Is.EqualTo(expected));
    }

    [TestCase("""{ "count": 5 }""", 5)]
    [TestCase("""{ "count": 4.6 }""", 5)]
    [TestCase("""{ "count": "12" }""", 12)]
    public void Test_ReadInt_ShouldReadNumbers_AndNumbersWrittenAsStrings(string json, int expected)
    {
        // Act
        var value = JsonElement.Parse(json).ReadInt("count");

        // Assert
        Assert.That(value, Is.EqualTo(expected));
    }

    [TestCase("{}")]
    [TestCase("""{ "count": "many" }""")]
    [TestCase("""{ "count": true }""")]
    public void Test_ReadDouble_ShouldReturnNull_WhenTheArgumentIsMissingOrNotANumber(string json)
    {
        // Act
        var value = JsonElement.Parse(json).ReadDouble("count");

        // Assert
        Assert.That(value, Is.Null);
    }
}
