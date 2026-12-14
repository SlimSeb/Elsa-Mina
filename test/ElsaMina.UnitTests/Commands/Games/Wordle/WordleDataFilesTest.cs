using ElsaMina.Commands;

namespace ElsaMina.UnitTests.Commands.Games.Wordle;

/// <summary>
/// Checks the word lists shipped in the Commands project's Data folder, copied next to the tests.
/// </summary>
public class WordleDataFilesTest
{
    private const string ENGLISH = "en";
    private const string FRENCH = "fr";

    private DataManager _dataManager;

    [SetUp]
    public void SetUp()
    {
        _dataManager = new DataManager(Path.Join(TestContext.CurrentContext.TestDirectory, "Data"));
    }

    [TestCase(ENGLISH)]
    [TestCase(FRENCH)]
    public void Test_WordleAnswers_ShouldBeUniqueFiveLetterWords_WhenShipped(string language)
    {
        // Act
        var answers = GetAnswers(language);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answers, Is.Not.Empty);
            Assert.That(answers, Has.All.Match("^[a-z]{5}$"));
            Assert.That(answers, Is.Unique);
        }
    }

    [TestCase(ENGLISH)]
    [TestCase(FRENCH)]
    public void Test_WordleAnswers_ShouldAllBeAcceptedGuesses_WhenShipped(string language)
    {
        // Arrange
        var answers = GetAnswers(language);
        var words = (language == FRENCH ? _dataManager.WordleWordsFr : _dataManager.WordleWords).ToHashSet();

        // Act
        var missingAnswers = answers.Where(answer => !words.Contains(answer)).ToList();

        // Assert
        Assert.That(missingAnswers, Is.Empty);
    }

    private IReadOnlyList<string> GetAnswers(string language)
    {
        return language == FRENCH ? _dataManager.WordleAnswersFr : _dataManager.WordleAnswers;
    }
}
