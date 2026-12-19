using System.Net;
using System.Text.Json;
using ElsaMina.Commands.Showdown.SmogonStats;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.Smogon;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Commands.Showdown.SmogonStats;

public class UsageStatsActionTest
{
    private ISmogonUsageDataProvider _smogonUsageDataProvider;
    private IClockService _clockService;
    private IContext _context;
    private UsageStatsAction _action;

    [SetUp]
    public void SetUp()
    {
        _smogonUsageDataProvider = Substitute.For<ISmogonUsageDataProvider>();
        _clockService = Substitute.For<IClockService>();
        _clockService.CurrentUtcDateTime.Returns(new DateTime(2026, 12, 17, 0, 0, 0, DateTimeKind.Utc));
        _context = Substitute.For<IContext>();
        _smogonUsageDataProvider.GetUsageDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
                Arg.Any<CancellationToken>())
            .Returns(new SmogonUsageDataDto
            {
                Info = new SmogonUsageInfoDto { Cutoff = 1825 },
                Data = new Dictionary<string, SmogonPokemonUsageDataDto>
                {
                    ["Kingambit"] = new() { Usage = 0.3 },
                    ["Great Tusk"] = new()
                    {
                        Usage = 0.25,
                        Abilities = new Dictionary<string, double> { ["Protosynthesis"] = 100 },
                        Moves = new Dictionary<string, double> { ["Headlong Rush"] = 95, ["Rapid Spin"] = 80 },
                        Items = new Dictionary<string, double> { ["Booster Energy"] = 60 },
                        Teammates = new Dictionary<string, double> { ["Kingambit"] = 40 },
                        ChecksAndCounters = new Dictionary<string, SmogonCheckDto>
                        {
                            ["Dragapult"] = new(100, 0.6, 0.05),
                            ["Skarmory"] = new(100, 0.7, 0.01),
                            ["Unreadable"] = null
                        }
                    }
                }
            });
        _action = new UsageStatsAction(_smogonUsageDataProvider, _clockService);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldDescribeTheUsage_ForLastMonth()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "great tusk", "format": "gen9ou" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Great Tusk in gen9ou, 2026-11, players rated 1825 or more"));
            Assert.That(result, Does.Contain("usage 25%, #2 of 2"));
            Assert.That(result, Does.Contain("Moves: Headlong Rush 95%, Rapid Spin 80%"));
            Assert.That(result, Does.Contain("Items: Booster Energy 60%"));
            Assert.That(result, Does.Contain("Best checks: Skarmory, Dragapult"));
            await _smogonUsageDataProvider.Received(1).GetUsageDataAsync("2026-11", "gen9ou", Level.VeryHigh,
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListTheMostUsedPokemon_WhenNoPokemonIsGiven()
    {
        // Arrange
        // #1 comes last: the answer follows the ranks
        var ranking = Enumerable.Range(2, 11)
            .Select(rank => new SmogonUsageRankingEntryDto(rank, $"Pokemon{rank}", 60 - rank * 1.5, 1000))
            .Append(new SmogonUsageRankingEntryDto(1, "Latias", 52.06368, 30529))
            .ToList();
        _smogonUsageDataProvider.GetUsageRankingAsync("2026-11", "gen4ou", Level.VeryHigh,
            Arg.Any<CancellationToken>()).Returns(ranking);
        _smogonUsageDataProvider.GetRatingCutoff("gen4ou", Level.VeryHigh).Returns(1760);

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen4ou" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith(
                "Most used Pokémon in gen4ou, 2026-11, players rated 1760 or more, of 12: #1 Latias 52.06%, " +
                "#2 Pokemon2 57%"));
            Assert.That(result, Does.EndWith("#10 Pokemon10 45%."));
            Assert.That(result, Does.Not.Contain("Pokemon11"));
            await _smogonUsageDataProvider.DidNotReceive().GetUsageDataAsync(Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<Level>(), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheRankingIsEmpty()
    {
        // Arrange
        _smogonUsageDataProvider.GetUsageRankingAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
            Arg.Any<CancellationToken>()).Returns([]);

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen4ou" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("No usage statistics for gen4ou in 2026-11."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSayThereAreNoStatistics_WhenSmogonHasNoRankingFile()
    {
        // Arrange
        _smogonUsageDataProvider.GetUsageRankingAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpException(HttpStatusCode.NotFound, "Not Found"));

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen9xyz" }"""));

        // Assert
        Assert.That(result, Does.StartWith("No usage statistics for gen9xyz in 2026-11: the format id may be wrong"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldAskForTheFormat_WhenItIsMissing()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "pokemon": "Great Tusk" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("Missing the format."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldUseTheMonthAskedFor()
    {
        // Act
        await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Great Tusk", "format": "gen9ou", "month": "2026-06" }"""));

        // Assert
        await _smogonUsageDataProvider.Received(1).GetUsageDataAsync("2026-06", "gen9ou", Level.VeryHigh,
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRefuseTheMonth_WhenItIsNotWrittenYearDashMonth()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Great Tusk", "format": "gen9ou", "month": "june" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("The month june is not written YYYY-MM."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenThePokemonHasNoUsage()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Pikachu", "format": "gen9ou" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("Pikachu has no usage in gen9ou in 2026-11."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldGiveTheFilesCutoff_WhenTheFormatHasAnotherCutoff()
    {
        // Arrange
        _smogonUsageDataProvider.GetUsageDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
                Arg.Any<CancellationToken>())
            .Returns(new SmogonUsageDataDto
            {
                Info = new SmogonUsageInfoDto { Cutoff = 1760 },
                Data = new Dictionary<string, SmogonPokemonUsageDataDto> { ["Lucario"] = new() { Usage = 0.099 } }
            });

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Lucario", "format": "gen4ou" }"""));

        // Assert
        Assert.That(result, Does.StartWith("Lucario in gen4ou, 2026-11, players rated 1760 or more: usage 9.9%"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSayAllPlayers_WhenTheFileHasNoCutoff()
    {
        // Arrange
        _smogonUsageDataProvider.GetUsageDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
                Arg.Any<CancellationToken>())
            .Returns(new SmogonUsageDataDto
            {
                Data = new Dictionary<string, SmogonPokemonUsageDataDto> { ["Lucario"] = new() { Usage = 0.099 } }
            });

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Lucario", "format": "gen4ou" }"""));

        // Assert
        Assert.That(result, Does.StartWith("Lucario in gen4ou, 2026-11, all players:"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSayThereAreNoStatistics_WhenSmogonHasNoFile()
    {
        // Arrange
        _smogonUsageDataProvider.GetUsageDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpException(HttpStatusCode.NotFound, "Not Found"));

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Great Tusk", "format": "gen9xyz" }"""));

        // Assert
        Assert.That(result, Does.StartWith("No usage statistics for gen9xyz in 2026-11"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSayTheStatisticsCouldNotBeRead_WhenTheFileCannotBeParsed()
    {
        // Arrange
        _smogonUsageDataProvider.GetUsageDataAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Level>(),
                Arg.Any<CancellationToken>())
            .ThrowsAsync(new JsonException("unexpected shape"));

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "pokemon": "Great Tusk", "format": "gen9ou" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("The usage statistics for gen9ou in 2026-11 could not be read."));
    }
}
