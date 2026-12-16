using ElsaMina.Commands;
using System.Text.Json;

namespace ElsaMina.UnitTests.Commands;

[TestFixture]
public class DataManagerTest
{
    private static readonly string[] WordleWordsSample = ["apple", "crane", "level"];
    private static readonly string[] WordleWordsFrSample = ["avion", "blanc"];
    private static readonly string[] WordleAnswersSample = ["eevee", "zubat"];
    private static readonly string[] WordleAnswersFrSample = ["evoli", "zarbi", "psyko"];
    private static readonly string[] SemantixWordsFrSample = ["mot", "arbre"];
    private static readonly string[] SemantixAnswersFrSample = ["soleil", "lune"];
    private static readonly string[] CachedWordleWordsSample = ["apple", "crane"];

    private string _tempDirectory;
    private DataManager _sut;

    [SetUp]
    public void SetUp()
    {
        _tempDirectory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString());
        Directory.CreateDirectory(_tempDirectory);
        _sut = new DataManager(_tempDirectory);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Test]
    public void Test_CountriesGameData_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(new
        {
            values = new[]
            {
                new { english_name = "France", french_name = "France", flag = "flag.png", location = "loc.png" }
            }
        });
        File.WriteAllText(Path.Combine(_tempDirectory, "countries_game.json"), json);

        // Act
        var result = _sut.CountriesGameData;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Countries, Is.Not.Null);
        var countriesList = result.Countries.ToList();
        Assert.That(countriesList, Has.Count.EqualTo(1));
        Assert.That(countriesList[0].EnglishName, Is.EqualTo("France"));
    }

    [Test]
    public void Test_PokemonDescriptions_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(new[]
        {
            new { EnglishName = "Pikachu", FrenchName = "Pikachu", Description = "Mouse Pokémon" }
        });
        File.WriteAllText(Path.Combine(_tempDirectory, "pokedesc.json"), json);

        // Act
        var result = _sut.PokemonDescriptions;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].EnglishName, Is.EqualTo("Pikachu"));
    }

    [Test]
    public void Test_CapitalCitiesGameData_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(new[]
        {
            new
            {
                country_en = "France",
                country_fr = "France",
                capital_en = "Paris",
                capital_fr = "Paris"
            }
        });
        File.WriteAllText(Path.Combine(_tempDirectory, "capital_cities.json"), json);

        // Act
        var result = _sut.CapitalCitiesGameData;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Capitals, Is.Not.Null);
        Assert.That(result.Capitals, Has.Count.EqualTo(1));
        Assert.That(result.Capitals[0].CapitalEnglish, Is.EqualTo("Paris"));
    }

    [Test]
    public void Test_WordleWords_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(WordleWordsSample);
        File.WriteAllText(Path.Combine(_tempDirectory, "wordle_words.json"), json);

        // Act
        var result = _sut.WordleWords;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result, Has.Count.EqualTo(3));
        Assert.That(result[0], Is.EqualTo("apple"));
    }

    [Test]
    public void Test_WordleWordsFr_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(WordleWordsFrSample);
        File.WriteAllText(Path.Combine(_tempDirectory, "wordle_words_fr.json"), json);

        // Act
        var result = _sut.WordleWordsFr;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result[0], Is.EqualTo("avion"));
    }

    [Test]
    public void Test_WordleAnswers_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(WordleAnswersSample);
        File.WriteAllText(Path.Combine(_tempDirectory, "wordle_answers.json"), json);

        // Act
        var result = _sut.WordleAnswers;

        // Assert
        Assert.That(result, Is.EqualTo(WordleAnswersSample));
    }

    [Test]
    public void Test_WordleAnswersFr_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(WordleAnswersFrSample);
        File.WriteAllText(Path.Combine(_tempDirectory, "wordle_answers_fr.json"), json);

        // Act
        var result = _sut.WordleAnswersFr;

        // Assert
        Assert.That(result, Is.EqualTo(WordleAnswersFrSample));
    }

    [Test]
    public void Test_SemantixWordsFr_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(SemantixWordsFrSample);
        File.WriteAllText(Path.Combine(_tempDirectory, "semantix_words_fr.json"), json);

        // Act
        var result = _sut.SemantixWordsFr;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result[0], Is.EqualTo("mot"));
    }

    [Test]
    public void Test_SemantixAnswersFr_ShouldLoadData_WhenPropertyAccessed()
    {
        // Arrange
        var json = JsonSerializer.Serialize(SemantixAnswersFrSample);
        File.WriteAllText(Path.Combine(_tempDirectory, "semantix_answers_fr.json"), json);

        // Act
        var result = _sut.SemantixAnswersFr;

        // Assert
        Assert.That(result, Is.Not.Null);
        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result[0], Is.EqualTo("soleil"));
    }

    [Test]
    public void Test_Properties_ShouldReturnCachedInstance_OnSubsequentAccesses()
    {
        // Arrange
        var json = JsonSerializer.Serialize(CachedWordleWordsSample);
        var filePath = Path.Combine(_tempDirectory, "wordle_words.json");
        File.WriteAllText(filePath, json);

        // Act
        var firstAccess = _sut.WordleWords;
        File.Delete(filePath); // Delete file to ensure second access does not re-read from disk
        var secondAccess = _sut.WordleWords;

        // Assert
        Assert.That(secondAccess, Is.SameAs(firstAccess));
    }

    [Test]
    public void Test_Properties_ShouldHandleMissingFilesGracefully_WhenFilesDoNotExist()
    {
        // Act & Assert (none of these should throw unhandled exceptions)
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_sut.CountriesGameData.Countries, Is.Empty);
            Assert.That(_sut.PokemonDescriptions, Is.Null);
            Assert.That(_sut.CapitalCitiesGameData.Capitals, Is.Empty);
            Assert.That(_sut.WordleWords, Is.Null);
            Assert.That(_sut.WordleWordsFr, Is.Null);
            Assert.That(_sut.WordleAnswers, Is.Null);
            Assert.That(_sut.WordleAnswersFr, Is.Null);
            Assert.That(_sut.SemantixWordsFr, Is.Null);
            Assert.That(_sut.SemantixAnswersFr, Is.Null);
        }
    }

    [Test]
    [NonParallelizable]
    public void Test_DefaultConstructor_ShouldLoadShippedData_WhenWorkingDirectoryIsElsewhere()
    {
        // Arrange: the Docker image runs the bot from its data volume, away from its assemblies
        var previousDirectory = Environment.CurrentDirectory;
        Environment.CurrentDirectory = _tempDirectory;
        try
        {
            var sut = new DataManager();

            // Act
            var words = sut.WordleWords;
            var answersFr = sut.WordleAnswersFr;

            // Assert
            using (Assert.EnterMultipleScope())
            {
                Assert.That(words, Is.Not.Empty);
                Assert.That(answersFr, Is.Not.Empty);
            }
        }
        finally
        {
            Environment.CurrentDirectory = previousDirectory;
        }
    }
}
