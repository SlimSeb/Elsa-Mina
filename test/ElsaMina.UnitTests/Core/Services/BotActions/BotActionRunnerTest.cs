using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.FeatureSwitches;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Telemetry;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Services.BotActions;

public class BotActionRunnerTest
{
    private const string FEATURE = "UnitTests";
    private static readonly string[] REGULAR_ACTION = ["regular_action"];
    private static readonly string[] PIKACHU = ["pikachu"];
    private static readonly string[] GEN9OU = ["gen9ou"];
    private static readonly DateTime NOW = new(2026, 12, 17, 12, 0, 0, DateTimeKind.Utc);

    private IFeatureSwitchService _featureSwitchService;
    private IClockService _clockService;
    private IConfiguration _configuration;
    private ITelemetryService _telemetryService;
    private IContext _context;
    private Rank _senderRank;
    private DateTime _now;

    [SetUp]
    public void SetUp()
    {
        _featureSwitchService = Substitute.For<IFeatureSwitchService>();
        _featureSwitchService.IsFeatureEnabled(Arg.Any<string>()).Returns(true);
        _now = NOW;
        _clockService = Substitute.For<IClockService>();
        _clockService.CurrentUtcDateTime.Returns(_ => _now);
        _configuration = Substitute.For<IConfiguration>();
        _configuration.Trigger.Returns("-");
        _telemetryService = Substitute.For<ITelemetryService>();
        _senderRank = Rank.Regular;
        _context = BuildContext("user", "room");
    }

    [Test]
    public void Test_GetToolsFor_ShouldOnlyOfferTheActionsTheSenderMayUse()
    {
        // Arrange
        var runner = BuildRunner(new FakeBotAction { Name = "regular_action" },
            new FakeBotAction { Name = "driver_action", RequiredRank = Rank.Driver });

        // Act
        var tools = runner.GetToolsFor(_context);

        // Assert
        Assert.That(tools.Select(tool => tool.Name), Is.EquivalentTo(REGULAR_ACTION));
    }

    [Test]
    public void Test_GetToolsFor_ShouldDescribeTheActions()
    {
        // Arrange
        var action = new FakeBotAction();
        var runner = BuildRunner(action);

        // Act
        var tool = runner.GetToolsFor(_context).Single();

        // Assert
        Assert.That(tool, Is.EqualTo(new LanguageModelTool(action.Name, action.Description,
            action.ParametersJsonSchema)));
    }

    [Test]
    public void Test_GetToolsFor_ShouldLeaveOutActions_WhenTheirFeatureIsDisabled()
    {
        // Arrange
        _featureSwitchService.IsFeatureEnabled(FEATURE).Returns(false);
        var runner = BuildRunner(new FakeBotAction());

        // Act
        var tools = runner.GetToolsFor(_context);

        // Assert
        Assert.That(tools, Is.Empty);
    }

    [Test]
    public void Test_GetToolsFor_ShouldOfferActions_WhenTheirFeatureIsDisabledButSenderIsWhitelisted()
    {
        // Arrange
        _featureSwitchService.IsFeatureEnabled(FEATURE).Returns(false);
        _context.IsSenderWhitelisted.Returns(true);
        var runner = BuildRunner(new FakeBotAction());

        // Act
        var tools = runner.GetToolsFor(_context);

        // Assert
        Assert.That(tools, Has.Count.EqualTo(1));
    }

    [Test]
    public void Test_GetToolsFor_ShouldLeaveOutWhitelistOnlyActions_WhenTheSenderIsNotWhitelisted()
    {
        // Arrange
        _senderRank = Rank.Admin;
        var runner = BuildRunner(new FakeBotAction { Name = "regular_action" },
            new FakeBotAction { Name = "whitelist_action", IsWhitelistOnly = true });

        // Act
        var tools = runner.GetToolsFor(_context);

        // Assert
        Assert.That(tools.Select(tool => tool.Name), Is.EquivalentTo(REGULAR_ACTION));
    }

    [Test]
    public async Task Test_RunAsync_ShouldRunAWhitelistOnlyAction_WhenTheSenderIsWhitelisted()
    {
        // Arrange
        _context.IsSenderWhitelisted.Returns(true);
        var action = new FakeBotAction { IsWhitelistOnly = true };
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall("fake_action", """{ "value": "on" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("done"));
    }

    [Test]
    public async Task Test_RunAsync_ShouldRunTheActionWithItsArguments_AndReturnItsResult()
    {
        // Arrange
        var action = new FakeBotAction { Result = "it worked" };
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall(action.Name, """{ "value": "pikachu" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("it worked"));
            Assert.That(action.ReceivedValues, Is.EqualTo(PIKACHU));
        }
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotRunAnything_WhenTheActionDoesNotExist()
    {
        // Arrange
        var action = new FakeBotAction();
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall("delete_everything", "{}"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("does not exist or this user may not use it"));
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotRunTheAction_WhenTheSenderRankIsTooLow()
    {
        // Arrange
        var action = new FakeBotAction { RequiredRank = Rank.Driver };
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall(action.Name, "{}"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("may not use it"));
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [TestCase("not json")]
    [TestCase("[1, 2]")]
    public async Task Test_RunAsync_ShouldNotRunTheAction_WhenTheArgumentsAreNotAJsonObject(string arguments)
    {
        // Arrange
        var action = new FakeBotAction();
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall(action.Name, arguments));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("must be a JSON object"));
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [Test]
    public async Task Test_RunAsync_ShouldReportTheFailure_WhenTheActionThrows()
    {
        // Arrange
        var action = new FakeBotAction { ExceptionToThrow = new InvalidOperationException("boom") };
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall(action.Name, "{}"));

        // Assert
        Assert.That(result, Is.EqualTo("The action fake_action failed."));
    }

    [Test]
    public async Task Test_RunAsync_ShouldKeepTheActionForConfirmation_WhenItRequiresOne()
    {
        // Arrange
        var action = new FakeBotAction { RequiresConfirmation = true };
        var runner = BuildRunner(action);

        // Act
        var result = await runner.RunAsync(_context, ToolCall(action.Name, """{ "value": "gen9ou" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("-confirm"));
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [Test]
    public async Task Test_ConfirmAsync_ShouldRunThePendingActionOnce()
    {
        // Arrange
        var action = new FakeBotAction { RequiresConfirmation = true, Result = "created" };
        var runner = BuildRunner(action);
        await runner.RunAsync(_context, ToolCall(action.Name, """{ "value": "gen9ou" }"""));

        // Act
        var firstResult = await runner.ConfirmAsync(_context);
        var secondResult = await runner.ConfirmAsync(_context);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(firstResult, Is.EqualTo("created"));
            Assert.That(secondResult, Is.Null);
            Assert.That(action.ReceivedValues, Is.EqualTo(GEN9OU));
        }
    }

    [Test]
    public async Task Test_ConfirmAsync_ShouldReturnNull_WhenThePendingActionExpired()
    {
        // Arrange
        var action = new FakeBotAction { RequiresConfirmation = true };
        var runner = BuildRunner(action);
        await runner.RunAsync(_context, ToolCall(action.Name, "{}"));
        _now = NOW.AddMinutes(3);

        // Act
        var result = await runner.ConfirmAsync(_context);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Null);
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [TestCase("otheruser", "room")]
    [TestCase("user", "otherroom")]
    public async Task Test_ConfirmAsync_ShouldReturnNull_WhenAnotherUserOrRoomConfirms(string userId, string roomId)
    {
        // Arrange
        var action = new FakeBotAction { RequiresConfirmation = true };
        var runner = BuildRunner(action);
        await runner.RunAsync(_context, ToolCall(action.Name, "{}"));

        // Act
        var result = await runner.ConfirmAsync(BuildContext(userId, roomId));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.Null);
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [Test]
    public async Task Test_ConfirmAsync_ShouldNotRunTheAction_WhenTheSenderLostTheRankMeanwhile()
    {
        // Arrange
        _senderRank = Rank.Driver;
        var action = new FakeBotAction { RequiresConfirmation = true, RequiredRank = Rank.Driver };
        var runner = BuildRunner(action);
        await runner.RunAsync(_context, ToolCall(action.Name, "{}"));
        _senderRank = Rank.Regular;

        // Act
        var result = await runner.ConfirmAsync(_context);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.Contain("no longer available"));
            Assert.That(action.ReceivedValues, Is.Empty);
        }
    }

    [TestCase("fake", "{}", "ok")]
    [TestCase("fake", "[]", "invalid_arguments")]
    [TestCase("made_up", "{}", "denied")]
    public async Task Test_RunAsync_ShouldRecordTheOutcome(string name, string arguments, string outcome)
    {
        // Arrange
        var runner = BuildRunner(new FakeBotAction { Name = "fake" });

        // Act
        await runner.RunAsync(_context, ToolCall(name, arguments));

        // Assert: a name the model made up is not a series of its own
        _telemetryService.Received(1).RecordBotAction(name == "fake" ? name : "unknown", outcome);
    }

    private BotActionRunner BuildRunner(params IBotAction[] actions)
    {
        return new BotActionRunner(actions, _featureSwitchService, _clockService, _configuration, _telemetryService);
    }

    private IContext BuildContext(string userId, string roomId)
    {
        var context = Substitute.For<IContext>();
        var sender = Substitute.For<IUser>();
        sender.UserId.Returns(userId);
        context.Sender.Returns(sender);
        context.RoomId.Returns(roomId);
        context.HasRankOrHigher(Arg.Any<Rank>()).Returns(callInfo => callInfo.Arg<Rank>() <= _senderRank);
        return context;
    }

    private static LanguageModelToolCall ToolCall(string name, string argumentsJson)
    {
        return new LanguageModelToolCall { Name = name, ArgumentsJson = argumentsJson };
    }
}
