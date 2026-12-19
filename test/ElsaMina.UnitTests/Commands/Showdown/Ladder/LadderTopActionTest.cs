using System.Net;
using System.Text.Json;
using ElsaMina.Commands.Showdown.Ladder;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Commands.Showdown.Ladder;

public class LadderTopActionTest
{
    private IHttpService _httpService;
    private IContext _context;
    private LadderTopAction _action;

    [SetUp]
    public void SetUp()
    {
        _httpService = Substitute.For<IHttpService>();
        _httpService.SendAsync<LadderDto>(Arg.Any<HttpRequest>(), Arg.Any<CancellationToken>()).Returns(
            new HttpResponse<LadderDto>
            {
                Data = new LadderDto
                {
                    TopList =
                    [
                        new LadderPlayerDto { Username = "Champion", Elo = 2100.4, Gxe = 90.12, Wins = 300, Losses = 50 },
                        new LadderPlayerDto { Username = "TeamX Ace", Elo = 2050, Gxe = 88, Wins = 200, Losses = 60 },
                        new LadderPlayerDto { Username = "Rival", Elo = 2000, Gxe = 85, Wins = 150, Losses = 70 },
                        new LadderPlayerDto { Username = "teamx rookie", Elo = 1950, Gxe = 80, Wins = 90, Losses = 60 }
                    ]
                }
            });
        _context = Substitute.For<IContext>();
        _action = new LadderTopAction(_httpService);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldGiveTheTopPlayers_WhenACountIsGiven()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen9ou", "count": 2 }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Top of the gen9ou ladder:\n" +
                                           "#1 Champion: Elo 2100, GXE 90.1%, 300-50\n" +
                                           "#2 TeamX Ace: Elo 2050, GXE 88.0%, 200-60"));
            await _httpService.Received(1).SendAsync<LadderDto>(
                Arg.Is<HttpRequest>(request => request.Uri == "https://pokemonshowdown.com/ladder/gen9ou.json"),
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldKeepTheLadderRanks_WhenFilteringByPrefix()
    {
        // Act
        var result = await _action.ExecuteAsync(_context,
            JsonElement.Parse("""{ "format": "gen9ou", "prefix": "TeamX" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("Top of the gen9ou ladder, among the names starting with teamx:\n" +
                                       "#2 TeamX Ace: Elo 2050, GXE 88.0%, 200-60\n" +
                                       "#4 teamx rookie: Elo 1950, GXE 80.0%, 90-60"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheLadderDoesNotExist()
    {
        // Arrange
        _httpService.SendAsync<LadderDto>(Arg.Any<HttpRequest>(), Arg.Any<CancellationToken>())
            .Throws(new HttpException(HttpStatusCode.NotFound, "Not found"));

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "format": "gen9fake" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("No ladder for gen9fake: the format id may be wrong."));
    }
}
