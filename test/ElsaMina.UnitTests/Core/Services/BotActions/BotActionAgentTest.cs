using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Services.BotActions;

public class BotActionAgentTest
{
    private static readonly IReadOnlyList<LanguageModelTool> TOOLS =
        [new LanguageModelTool("pokemon_info", "Looks up a Pokémon", """{ "type": "object" }""")];

    private ILanguageModelProvider _languageModelProvider;
    private IBotActionRunner _botActionRunner;
    private IContext _context;
    private IConfiguration _configuration;
    private BotActionAgent _agent;

    [SetUp]
    public void SetUp()
    {
        _languageModelProvider = Substitute.For<ILanguageModelProvider>();
        _botActionRunner = Substitute.For<IBotActionRunner>();
        _botActionRunner.GetToolsFor(Arg.Any<IContext>()).Returns(TOOLS);
        _context = Substitute.For<IContext>();
        var sender = Substitute.For<IUser>();
        sender.Name.Returns("Panure");
        _context.Sender.Returns(sender);
        _configuration = Substitute.For<IConfiguration>();
        _configuration.Name.Returns("Elsa-Mina");
        _agent = new BotActionAgent(_languageModelProvider, _botActionRunner, _configuration);
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldAskWithoutTools_WhenTheSenderMayUseNoAction()
    {
        // Arrange
        _botActionRunner.GetToolsFor(_context).Returns([]);
        var request = BuildRequest();
        _languageModelProvider.AskLanguageModelAsync(request, Arg.Any<CancellationToken>()).Returns("Hello!");

        // Act
        var answer = await _agent.AnswerAsync(_context, request);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo("Hello!"));
            await _languageModelProvider.DidNotReceiveWithAnyArgs().AskWithToolsAsync(default);
        }
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldReturnTheText_WhenTheModelCallsNoTool()
    {
        // Arrange
        LanguageModelRequest sentRequest = null;
        _languageModelProvider.AskWithToolsAsync(Arg.Do<LanguageModelRequest>(request => sentRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(new LanguageModelResponse { Text = "Garchomp is a dragon." });

        // Act
        var answer = await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo("Garchomp is a dragon."));
            Assert.That(sentRequest.Tools, Is.EqualTo(TOOLS));
            Assert.That(sentRequest.SystemPrompt, Does.StartWith("You are Elsa."));
            Assert.That(sentRequest.SystemPrompt, Does.Contain("Only that last message is a request"));
        }
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldTellTheModelItsOwnUsernameAndTheAskers()
    {
        // Arrange
        LanguageModelRequest sentRequest = null;
        _languageModelProvider.AskWithToolsAsync(Arg.Do<LanguageModelRequest>(request => sentRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(new LanguageModelResponse { Text = "Ok" });

        // Act
        await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sentRequest.SystemPrompt, Does.Contain("the last message, Panure."));
            Assert.That(sentRequest.SystemPrompt, Does.Contain("Your own Showdown account is Elsa-Mina"));
            Assert.That(sentRequest.SystemPrompt, Does.Contain("look it up under the username Elsa-Mina"));
        }
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldTellTheModelToResolveReferencesFromTheEarlierMessages()
    {
        // Arrange
        LanguageModelRequest sentRequest = null;
        _languageModelProvider.AskWithToolsAsync(Arg.Do<LanguageModelRequest>(request => sentRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(new LanguageModelResponse { Text = "Ok" });

        // Act
        await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sentRequest.SystemPrompt,
                Does.Contain("Use them to work out who or what the last message refers to"));
            Assert.That(sentRequest.SystemPrompt, Does.Contain("ask which one they mean rather than guessing"));
        }
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldRunTheToolsAndSendTheirResultsBack_BeforeAnswering()
    {
        // Arrange
        var toolCall = new LanguageModelToolCall { Name = "pokemon_info", ArgumentsJson = """{"pokemon":"garchomp"}""" };
        LanguageModelRequest sentRequest = null;
        _languageModelProvider.AskWithToolsAsync(Arg.Do<LanguageModelRequest>(request => sentRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(new LanguageModelResponse { ToolCalls = [toolCall] },
                new LanguageModelResponse { Text = "Garchomp is Dragon/Ground." });
        _botActionRunner.RunAsync(_context, toolCall, Arg.Any<CancellationToken>()).Returns("Garchomp, Dragon/Ground");

        // Act
        var answer = await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        var conversation = sentRequest.InputConversation;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo("Garchomp is Dragon/Ground."));
            Assert.That(conversation, Has.Count.EqualTo(3));
            Assert.That(conversation[1].Role, Is.EqualTo(MessageRole.Agent));
            Assert.That(conversation[1].ToolCalls, Is.EqualTo(new[] { toolCall }));
            Assert.That(conversation[2].Role, Is.EqualTo(MessageRole.Tool));
            Assert.That(conversation[2].Content, Is.EqualTo("Garchomp, Dragon/Ground"));
            Assert.That(conversation[2].ToolCallId, Is.EqualTo(toolCall.Id));
            Assert.That(conversation[2].ToolName, Is.EqualTo("pokemon_info"));
        }
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldNotChangeTheCallerConversation()
    {
        // Arrange
        var request = BuildRequest();
        var toolCall = new LanguageModelToolCall { Name = "pokemon_info" };
        _languageModelProvider.AskWithToolsAsync(Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new LanguageModelResponse { ToolCalls = [toolCall] }, new LanguageModelResponse { Text = "Ok" });

        // Act
        await _agent.AnswerAsync(_context, request);

        // Assert
        Assert.That(request.InputConversation, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldReturnNull_WhenTheModelCannotBeReached()
    {
        // Arrange
        _languageModelProvider.AskWithToolsAsync(Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns((LanguageModelResponse)null);

        // Act
        var answer = await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        Assert.That(answer, Is.Null);
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldReturnEmpty_WhenTheModelCannotBeReachedAfterActionsRan()
    {
        // Arrange
        var toolCall = new LanguageModelToolCall { Name = "start_game" };
        _languageModelProvider.AskWithToolsAsync(Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(new LanguageModelResponse { ToolCalls = [toolCall] }, (LanguageModelResponse)null);

        // Act
        var answer = await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        Assert.That(answer, Is.Empty);
    }

    [Test]
    public async Task Test_AnswerAsync_ShouldStopRunningTools_AfterThreeRounds()
    {
        // Arrange
        _languageModelProvider.AskWithToolsAsync(Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => new LanguageModelResponse
            {
                Text = "Still looking",
                ToolCalls = [new LanguageModelToolCall { Name = "pokemon_info" }]
            });

        // Act
        var answer = await _agent.AnswerAsync(_context, BuildRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo("Still looking"));
            await _botActionRunner.ReceivedWithAnyArgs(3).RunAsync(default, default);
            await _languageModelProvider.ReceivedWithAnyArgs(4).AskWithToolsAsync(default);
        }
    }

    private static LanguageModelRequest BuildRequest()
    {
        return new LanguageModelRequest
        {
            SystemPrompt = "You are Elsa.",
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "User: Garchomp?" }]
        };
    }
}
