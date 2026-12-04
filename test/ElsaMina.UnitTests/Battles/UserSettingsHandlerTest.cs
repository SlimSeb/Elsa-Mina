using ElsaMina.Battles;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles;

[TestFixture]
public class UserSettingsHandlerTest
{
    private ILadderBotsService _ladderBotsService;
    private UserSettingsHandler _handler;

    [SetUp]
    public void SetUp()
    {
        _ladderBotsService = Substitute.For<ILadderBotsService>();
        _handler = new UserSettingsHandler(_ladderBotsService);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Test_HandleReceivedMessageAsync_ShouldReadTheLadderBotsSetting(bool allowed)
    {
        // Arrange: as Showdown sends it after /allowbots or /blockbots
        var settings = $$"""{"blockChallenges":false,"blockPMs":false,"allowLadderBots":{{(allowed ? "true" : "false")}},"language":null}""";

        // Act
        await _handler.HandleReceivedMessageAsync(["", "updateuser", " Elsa-Mina", "1", "101", settings]);

        // Assert
        _ladderBotsService.Received(1).OnSettingReceived(allowed);
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldIgnoreSettings_WithoutTheLadderBotsSetting()
    {
        // Act
        await _handler.HandleReceivedMessageAsync(
            ["", "updateuser", " Guest 1", "0", "1", """{"blockChallenges":false,"language":null}"""]);

        // Assert
        _ladderBotsService.DidNotReceive().OnSettingReceived(Arg.Any<bool>());
    }

    [TestCase("not json")]
    [TestCase(null)]
    public async Task Test_HandleReceivedMessageAsync_ShouldIgnoreMessage_WhenSettingsAreMissingOrUnreadable(
        string settings)
    {
        // Arrange
        string[] parts = settings == null
            ? ["", "updateuser", " Elsa-Mina", "1", "101"]
            : ["", "updateuser", " Elsa-Mina", "1", "101", settings];

        // Act
        await _handler.HandleReceivedMessageAsync(parts);

        // Assert
        _ladderBotsService.DidNotReceive().OnSettingReceived(Arg.Any<bool>());
    }
}
