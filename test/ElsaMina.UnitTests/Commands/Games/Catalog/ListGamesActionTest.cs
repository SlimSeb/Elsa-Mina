using System.Text.Json;
using ElsaMina.Commands.Games.Catalog;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Config;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.Catalog;

public class ListGamesActionTest
{
    private static readonly string[] ROOM_WIDE_GAMES = ["guessinggame", "scattergories"];

    private IConfiguration _configuration;
    private IContext _context;
    private ListGamesAction _action;

    [SetUp]
    public void SetUp()
    {
        _configuration = Substitute.For<IConfiguration>();
        _configuration.Trigger.Returns("-");
        _context = Substitute.For<IContext>();
        _context.GetString(Arg.Any<string>()).Returns(callInfo => $"name of {callInfo.Arg<string>()}");
        _action = new ListGamesAction(_configuration);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListEveryGame()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        var lines = result.Split('\n');
        using (Assert.EnterMultipleScope())
        {
            Assert.That(lines, Has.Length.EqualTo(GamesCatalog.Games.Count));
            Assert.That(lines, Does.Contain(
                "wordle: name of games_wordle (Solo, started by Voiced or higher, playable in private messages, " +
                "leaderboard: -wll)"));
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldOnlyListTheGamesOfTheModeAskedFor()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "mode": "roomwide" }"""));

        // Assert
        Assert.That(result.Split('\n').Select(line => line.Split(':')[0]),
            Is.EqualTo(ROOM_WIDE_GAMES));
    }
}
