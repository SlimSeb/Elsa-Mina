using System.Globalization;
using ElsaMina.Commands;
using ElsaMina.Commands.Games.Wordle;
using ElsaMina.Core.Services.Clock;
using ElsaMina.DataAccess;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.Wordle;

public class WordleDailyServiceTest
{
    private static readonly CultureInfo ENGLISH = new("en-US");
    private static readonly CultureInfo FRENCH = new("fr-FR");

    private static readonly string[] ENGLISH_ANSWERS = ["EEVEE", "ZUBAT", "DITTO", "GHOST"];
    private static readonly string[] FRENCH_ANSWERS = ["EVOLI", "ZARBI", "PSYKO", "ACIER"];
    private static readonly string[] ENGLISH_ANSWER_LIST = ["eevee", "zubat", "ditto", "ghost"];
    private static readonly string[] FRENCH_ANSWER_LIST = ["evoli", "zarbi", "psyko", "acier"];
    private static readonly string[] ENGLISH_WORDS = ["apple", "crane", "level", "eevee", "zubat", "ditto", "ghost"];
    private static readonly string[] FRENCH_WORDS = ["avion", "blanc", "carte", "evoli", "zarbi", "psyko", "acier"];

    // UTC+14, the earliest timezone, so a UTC instant late in the day can already be the next day there.
    private static readonly TimeZoneInfo AHEAD_TIMEZONE =
        TimeZoneInfo.CreateCustomTimeZone("ahead", TimeSpan.FromHours(14), "ahead", "ahead");

    private WordleDailyService _service;
    private IClockService _mockClockService;
    private IDataManager _mockDataManager;
    private IBotDbContextFactory _mockDbContextFactory;

    [SetUp]
    public void SetUp()
    {
        _mockClockService = Substitute.For<IClockService>();
        _mockDataManager = Substitute.For<IDataManager>();
        _mockDbContextFactory = Substitute.For<IBotDbContextFactory>();
        _mockDataManager.WordleWords.Returns(ENGLISH_WORDS);
        _mockDataManager.WordleWordsFr.Returns(FRENCH_WORDS);
        _mockDataManager.WordleAnswers.Returns(ENGLISH_ANSWER_LIST);
        _mockDataManager.WordleAnswersFr.Returns(FRENCH_ANSWER_LIST);

        _service = new WordleDailyService(_mockClockService, _mockDataManager, _mockDbContextFactory);
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldBeStable_ForTheSameDay()
    {
        // Arrange
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 10, 0, 0, DateTimeKind.Utc));

        // Act
        var first = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);
        var second = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);

        // Assert
        Assert.That(first, Is.EqualTo(second));
        Assert.That(first, Is.Not.Empty);
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldNotDependOnTimeOfDay()
    {
        // Arrange
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 0, 1, 0, DateTimeKind.Utc));
        var morning = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 23, 59, 0, DateTimeKind.Utc));

        // Act
        var night = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);

        // Assert
        Assert.That(morning, Is.EqualTo(night));
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldChange_FromOneDayToTheNext()
    {
        // Arrange
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc));
        var day1 = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 2, 12, 0, 0, DateTimeKind.Utc));

        // Act
        var day2 = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);

        // Assert
        Assert.That(day1, Is.Not.EqualTo(day2));
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldTakeRoomTimezoneIntoAccount()
    {
        // Arrange: late on June 1st UTC is already June 2nd in a UTC+14 timezone.
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 23, 0, 0, DateTimeKind.Utc));

        // Act
        var utcAnswer = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);
        var aheadAnswer = _service.GetDailyAnswer(ENGLISH, AHEAD_TIMEZONE);

        // Assert
        Assert.That(utcAnswer, Is.Not.EqualTo(aheadAnswer));
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldReturnEmpty_WhenNoAnswersAvailable()
    {
        // Arrange
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc));
        _mockDataManager.WordleAnswers.Returns(new List<string>());

        // Act
        var answer = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);

        // Assert
        Assert.That(answer, Is.Empty);
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldReturnAnUppercaseWordFromTheAnswerList()
    {
        // Arrange
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc));

        // Act
        var answer = _service.GetDailyAnswer(ENGLISH, TimeZoneInfo.Utc);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo(answer.ToUpperInvariant()));
            Assert.That(ENGLISH_ANSWERS, Does.Contain(answer));
        }
    }

    [Test]
    public void Test_GetDailyAnswer_ShouldUseFrenchList_WhenCultureIsFrench()
    {
        // Arrange
        _mockClockService.CurrentUtcDateTime.Returns(new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc));

        // Act
        var answer = _service.GetDailyAnswer(FRENCH, TimeZoneInfo.Utc);

        // Assert
        Assert.That(FRENCH_ANSWERS, Does.Contain(answer));
    }

    [Test]
    public void Test_GetWords_ShouldReturnEnglishList_WhenCultureIsNotFrench()
    {
        // Act
        var words = _service.GetWords(ENGLISH);

        // Assert
        Assert.That(words, Is.EqualTo(ENGLISH_WORDS));
    }

    [Test]
    public void Test_GetWords_ShouldReturnFrenchList_WhenCultureIsFrench()
    {
        // Act
        var words = _service.GetWords(FRENCH);

        // Assert
        Assert.That(words, Is.EqualTo(FRENCH_WORDS));
    }

    [Test]
    public void Test_GetAnswers_ShouldReturnEnglishAnswers_WhenCultureIsNotFrench()
    {
        // Act
        var answers = _service.GetAnswers(ENGLISH);

        // Assert
        Assert.That(answers, Is.EqualTo(ENGLISH_ANSWER_LIST));
    }

    [Test]
    public void Test_GetAnswers_ShouldReturnFrenchAnswers_WhenCultureIsFrench()
    {
        // Act
        var answers = _service.GetAnswers(FRENCH);

        // Assert
        Assert.That(answers, Is.EqualTo(FRENCH_ANSWER_LIST));
    }

    [Test]
    public void Test_GetAnswers_ShouldReturnEnglishAnswers_WhenFrenchAnswersAreMissing()
    {
        // Arrange
        _mockDataManager.WordleAnswersFr.Returns((IReadOnlyList<string>)null);

        // Act
        var answers = _service.GetAnswers(FRENCH);

        // Assert
        Assert.That(answers, Is.EqualTo(ENGLISH_ANSWER_LIST));
    }
}
