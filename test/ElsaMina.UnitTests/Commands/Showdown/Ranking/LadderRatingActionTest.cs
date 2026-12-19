using System.Text.Json;
using ElsaMina.Commands.Showdown.Ranking;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Showdown.Ranking;

public class LadderRatingActionTest
{
    private IShowdownRanksProvider _showdownRanksProvider;
    private IContext _context;
    private LadderRatingAction _action;

    [SetUp]
    public void SetUp()
    {
        _showdownRanksProvider = Substitute.For<IShowdownRanksProvider>();
        _showdownRanksProvider.GetRankingDataAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([
            new RankingDataDto { FormatId = "gen9ou", Elo = 1500.4, Gxe = 60.26, Wins = 30, Losses = 20 },
            new RankingDataDto { FormatId = "gen9randombattle", Elo = 1700, Gxe = 80, Wins = 75, Losses = 25 }
        ]);
        _context = Substitute.For<IContext>();
        var sender = Substitute.For<IUser>();
        sender.UserId.Returns("sender");
        _context.Sender.Returns(sender);
        _action = new LadderRatingAction(_showdownRanksProvider);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListEveryRating_BestGxeFirst()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "user": "Some Player" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Ladder ratings of someplayer:\n" +
                                           "gen9randombattle: Elo 1700, GXE 80.0%, 75-25 (75.0% won)\n" +
                                           "gen9ou: Elo 1500, GXE 60.3%, 30-20 (60.0% won)"));
            await _showdownRanksProvider.Received(1).GetRankingDataAsync("someplayer", Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldOnlyGiveTheFormat_WhenOneIsGiven()
    {
        // Act
        var result = await _action.ExecuteAsync(_context,
            JsonElement.Parse("""{ "user": "someplayer", "format": "[Gen 9] OU" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("Ladder ratings of someplayer:\ngen9ou: Elo 1500, GXE 60.3%, 30-20 (60.0% won)"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldLookUpTheSender_WhenNoUserIsGiven()
    {
        // Act
        await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        await _showdownRanksProvider.Received(1).GetRankingDataAsync("sender", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheUserHasNoRatingInTheFormat()
    {
        // Act
        var result = await _action.ExecuteAsync(_context,
            JsonElement.Parse("""{ "user": "someplayer", "format": "gen1ou" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("someplayer has no rating in gen1ou."));
    }
}
