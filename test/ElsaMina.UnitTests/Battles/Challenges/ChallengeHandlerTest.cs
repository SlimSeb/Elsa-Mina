using ElsaMina.Battles;
using ElsaMina.Battles.Challenges;
using ElsaMina.Core;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Formats;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Challenges;

[TestFixture]
public class ChallengeHandlerTest
{
    private static readonly string[] CHALLENGE_PARTS = ["", "pm", " Other Bot", " Gladion", "/challenge gen9randombattle"];

    private IChallengeService _challengeService;
    private IConfiguration _configuration;
    private ILadderingService _ladderingService;
    private IBot _bot;
    private IFormatsManager _formatsManager;
    private ChallengeHandler _handler;

    [SetUp]
    public void SetUp()
    {
        _challengeService = Substitute.For<IChallengeService>();
        _configuration = Substitute.For<IConfiguration>();
        _configuration.Name.Returns("Gladion");
        _ladderingService = Substitute.For<ILadderingService>();
        _ladderingService.Format.Returns((string)null);
        _bot = Substitute.For<IBot>();
        _formatsManager = Substitute.For<IFormatsManager>();
        _handler = new ChallengeHandler(_challengeService, _configuration, _ladderingService, _bot, _formatsManager);
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldAnswerChallenge_WhenOnShowdown()
    {
        // Act
        await _handler.HandleReceivedMessageAsync(CHALLENGE_PARTS);

        // Assert
        await _challengeService.Received(1)
            .HandleChallengeAsync("otherbot", "gen9randombattle", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldNotAnswerChallenge_WhenOnTheArena()
    {
        // Arrange
        _configuration.IsArena.Returns(true);

        // Act
        await _handler.HandleReceivedMessageAsync(CHALLENGE_PARTS);

        // Assert
        await _challengeService.DidNotReceiveWithAnyArgs().HandleChallengeAsync(null, null, CancellationToken.None);
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldRejectChallengeAndSayWhy_WhenLaddering()
    {
        // Arrange
        _ladderingService.Format.Returns("gen9randombattle");
        _formatsManager.GetCleanFormat("gen9randombattle").Returns("[Gen 9] Random Battle");

        // Act
        await _handler.HandleReceivedMessageAsync(CHALLENGE_PARTS);

        // Assert
        _bot.Received(1).Send("|/reject otherbot");
        _bot.Received(1).Send(
            "|/pm otherbot, Sorry, I am laddering in [Gen 9] Random Battle, I do not accept challenges until I stop.");
        await _challengeService.DidNotReceiveWithAnyArgs().HandleChallengeAsync(null, null, CancellationToken.None);
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldNotRejectAnything_WhenNotLaddering()
    {
        // Act
        await _handler.HandleReceivedMessageAsync(CHALLENGE_PARTS);

        // Assert
        _bot.DidNotReceiveWithAnyArgs().Send(null);
    }
}
