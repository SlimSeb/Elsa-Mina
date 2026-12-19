using System.Text.Json;
using System.Text.Json.Serialization;
using ElsaMina.Core.Services.Smogon;

namespace ElsaMina.UnitTests.Core.Services.Smogon;

[TestFixture]
public class SmogonCheckDtoJsonConverterTest
{
    // The options HttpService reads responses with
    private static readonly JsonSerializerOptions HTTP_SERVICE_OPTIONS = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    [Test]
    public void Test_Read_ShouldReadTheNamedValues_WhenTheCheckIsAnObject()
    {
        // Act
        var check = JsonSerializer.Deserialize<SmogonCheckDto>("""{"n": 32.5, "p": 0.29, "d": 0.08}""");

        // Assert
        Assert.That(check, Is.EqualTo(new SmogonCheckDto(32.5, 0.29, 0.08)));
    }

    [Test]
    public void Test_Read_ShouldReadTheValuesInOrder_WhenTheCheckIsAnArray()
    {
        // Act
        var check = JsonSerializer.Deserialize<SmogonCheckDto>("[32.5, 0.29, 0.08]");

        // Assert
        Assert.That(check, Is.EqualTo(new SmogonCheckDto(32.5, 0.29, 0.08)));
    }

    [Test]
    public void Test_Read_ShouldIgnoreUnknownKeys_WhenTheCheckIsAnObject()
    {
        // Act
        var check = JsonSerializer.Deserialize<SmogonCheckDto>(
            """{"d": 0.08, "extra": {"nested": [1, 2]}, "p": 0.29, "n": 32.5}""");

        // Assert
        Assert.That(check, Is.EqualTo(new SmogonCheckDto(32.5, 0.29, 0.08)));
    }

    [TestCase("\"unknown\"")]
    [TestCase("42")]
    [TestCase("[1, 2]")]
    [TestCase("[1, 2, 3, 4]")]
    [TestCase("[1, \"two\", 3]")]
    [TestCase("""{"n": 1, "p": 0.5}""")]
    [TestCase("""{"n": 1, "p": "high", "d": 0.1}""")]
    [TestCase("null")]
    public void Test_Read_ShouldReadNull_WhenTheCheckHasAnotherShape(string json)
    {
        // Act
        var check = JsonSerializer.Deserialize<SmogonCheckDto>(json);

        // Assert
        Assert.That(check, Is.Null);
    }

    [Test]
    public void Test_Deserialize_ShouldReadEveryCheck_WhenAUsageFileMixesBothShapes()
    {
        // Arrange
        const string json = """
            {
              "info": {"metagame": "gen4ou", "cutoff": 1760},
              "data": {
                "Latias": {
                  "usage": 0.3,
                  "Checks and Counters": {
                    "Gyarados": {"n": 32.5, "p": 0.29, "d": 0.08},
                    "Jirachi": [54.6, 0.67, 0.06],
                    "Odd": "unknown"
                  },
                  "Moves": {"dracometeor": 90}
                }
              }
            }
            """;

        // Act
        var usageData = JsonSerializer.Deserialize<SmogonUsageDataDto>(json, HTTP_SERVICE_OPTIONS);

        // Assert
        var latias = usageData.Data["Latias"];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(usageData.Info.Cutoff, Is.EqualTo(1760));
            Assert.That(latias.ChecksAndCounters["Gyarados"], Is.EqualTo(new SmogonCheckDto(32.5, 0.29, 0.08)));
            Assert.That(latias.ChecksAndCounters["Jirachi"], Is.EqualTo(new SmogonCheckDto(54.6, 0.67, 0.06)));
            Assert.That(latias.ChecksAndCounters["Odd"], Is.Null);
            Assert.That(latias.Moves["dracometeor"], Is.EqualTo(90));
        }
    }

    [Test]
    public void Test_Write_ShouldWriteTheObjectShape()
    {
        // Act
        var json = JsonSerializer.Serialize(new SmogonCheckDto(32.5, 0.29, 0.08));

        // Assert
        Assert.That(json, Is.EqualTo("""{"n":32.5,"p":0.29,"d":0.08}"""));
    }
}
