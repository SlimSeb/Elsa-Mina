using System.Text.Json;
using ElsaMina.Battles;
using ElsaMina.Battles.Challenges;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Formats;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Challenges;

public class ChallengeUserActionTest
{
    private static readonly string[] FORMATS = ["[Gen 9] OU", "[Gen 9] Random Battle"];

    private IChallengeService _challengeService;
    private IFormatsManager _formatsManager;
    private ILadderingService _ladderingService;
    private IContext _context;
    private ChallengeUserAction _action;

    [SetUp]
    public void SetUp()
    {
        _challengeService = Substitute.For<IChallengeService>();
        _challengeService.ChallengeAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ChallengeResult.Sent);
        _formatsManager = Substitute.For<IFormatsManager>();
        _formatsManager.Formats.Returns(FORMATS);
        _ladderingService = Substitute.For<ILadderingService>();
        _context = Substitute.For<IContext>();
        var sender = Substitute.For<IUser>();
        sender.UserId.Returns("ash");
        _context.Sender.Returns(sender);
        _action = new ChallengeUserAction(_challengeService, _formatsManager, _ladderingService);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldChallengeTheSender()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("Ash", "gen9randombattle"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Challenge sent to ash in gen9randombattle"));
            await _challengeService.Received(1).ChallengeAsync("ash", "gen9randombattle",
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotChallengeSomeoneElse_WhenTheSenderIsNotStaff()
    {
        // Arrange
        _context.HasRankOrHigher(Rank.Driver).Returns(false);

        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("misty", "gen9ou"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("only ask the bot to challenge themselves"));
            await _challengeService.DidNotReceiveWithAnyArgs().ChallengeAsync(default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldChallengeSomeoneElse_WhenTheSenderIsStaff()
    {
        // Arrange
        _context.HasRankOrHigher(Rank.Driver).Returns(true);

        // Act
        await _action.ExecuteAsync(_context, Arguments("misty", "gen9ou"));

        // Assert
        await _challengeService.Received(1).ChallengeAsync("misty", "gen9ou", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotChallenge_WhenTheBotIsLaddering()
    {
        // Arrange
        _ladderingService.Format.Returns("gen9ou");

        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("ash", "gen9ou"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("laddering"));
            await _challengeService.DidNotReceiveWithAnyArgs().ChallengeAsync(default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotChallenge_WhenTheFormatDoesNotExist()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("ash", "gen9pikachucup"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("There is no format gen9pikachucup on the server."));
            await _challengeService.DidNotReceiveWithAnyArgs().ChallengeAsync(default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldChallenge_WhenTheServerFormatsAreNotKnownYet()
    {
        // Arrange
        _formatsManager.Formats.Returns([]);

        // Act
        await _action.ExecuteAsync(_context, Arguments("ash", "gen9pikachucup"));

        // Assert
        await _challengeService.Received(1).ChallengeAsync("ash", "gen9pikachucup", Arg.Any<CancellationToken>());
    }

    [TestCase(ChallengeResult.NoTeam, "The bot has no valid team for gen9ou.")]
    [TestCase(ChallengeResult.TeamsNotChecked, "The bot could not check its teams")]
    public async Task Test_ExecuteAsync_ShouldExplainWhyTheChallengeWasNotSent(ChallengeResult challengeResult,
        string expected)
    {
        // Arrange
        _challengeService.ChallengeAsync("ash", "gen9ou", Arg.Any<CancellationToken>()).Returns(challengeResult);

        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("ash", "gen9ou"));

        // Assert
        Assert.That(result, Does.StartWith(expected));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldAskForTheUserAndTheFormat_WhenOneIsMissing()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "user": "ash" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("Missing the user or the format."));
    }

    private static JsonElement Arguments(string user, string format)
    {
        return JsonElement.Parse($$"""{ "user": "{{user}}", "format": "{{format}}" }""");
    }
}
