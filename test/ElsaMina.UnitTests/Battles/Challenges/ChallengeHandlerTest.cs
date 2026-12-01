using ElsaMina.Battles.Challenges;
using ElsaMina.Core.Services.Config;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Challenges;

[TestFixture]
public class ChallengeHandlerTest
{
    private static readonly string[] CHALLENGE_PARTS = ["", "pm", " Other Bot", " Gladion", "/challenge gen9randombattle"];

    private IChallengeService _challengeService;
    private IConfiguration _configuration;
    private ChallengeHandler _handler;

    [SetUp]
    public void SetUp()
    {
        _challengeService = Substitute.For<IChallengeService>();
        _configuration = Substitute.For<IConfiguration>();
        _configuration.Name.Returns("Gladion");
        _handler = new ChallengeHandler(_challengeService, _configuration);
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
}
