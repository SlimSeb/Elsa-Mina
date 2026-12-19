using System.Globalization;
using ElsaMina.Commands.Ai.Chat;
using ElsaMina.Commands.Ai.TextToSpeech;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.Resources;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Ai.Chat;

public class AskElsaCommandTest
{
    private IConfiguration _mockConfiguration;
    private IResourcesService _mockResourcesService;
    private IPersonalityService _mockPersonalityService;
    private IBotActionAgent _mockBotActionAgent;
    private IAiTextToSpeechProvider _mockTextToSpeechProvider;
    private IConversationHistoryService _mockConversationHistory;
    private AskElsaCommand _command;

    [SetUp]
    public void SetUp()
    {
        _mockConfiguration = Substitute.For<IConfiguration>();
        _mockConfiguration.Name.Returns("Elsa");
        _mockResourcesService = Substitute.For<IResourcesService>();
        _mockPersonalityService = Substitute.For<IPersonalityService>();
        _mockPersonalityService.GetPersonality(Arg.Any<string>()).Returns(BotPersonality.Silly);
        _mockBotActionAgent = Substitute.For<IBotActionAgent>();
        _mockTextToSpeechProvider = Substitute.For<IAiTextToSpeechProvider>();
        _mockConversationHistory = Substitute.For<IConversationHistoryService>();
        _mockConversationHistory.BuildConversation(Arg.Any<IRoom>(), Arg.Any<IUser>(), Arg.Any<string>())
            .Returns(new List<LanguageModelMessage>());

        _command = new AskElsaCommand(
            _mockConfiguration,
            _mockResourcesService,
            _mockPersonalityService,
            _mockBotActionAgent,
            _mockTextToSpeechProvider,
            _mockConversationHistory
        );
    }
    
    [Test]
    public void Test_RequiredRank_ShouldBeDriver()
    {
        Assert.That(_command.RequiredRank, Is.EqualTo(Rank.Driver));
    }

    [Test]
    public async Task RunAsync_ShouldReplyWithText_WhenAudioIsNotRequested()
    {
        // Arrange
        var mockContext = BuildContext("ask", "What is the weather?");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns("It's sunny.");

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.Received(1).Reply("It's sunny.");
    }

    [Test]
    public async Task RunAsync_ShouldReplyWithAudio_WhenAudioIsRequested()
    {
        // Arrange
        var mockContext = BuildContext("askaudio", "What is the weather?");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns("It's sunny.");
        _mockTextToSpeechProvider.GetTextToSpeechAudioUrlAsync(Arg.Any<string>(), Arg.Any<VoiceType>(), Arg.Any<CancellationToken>())
            .Returns("https://example.com/audio.mp3");

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.Received(1).ReplyHtml("""<audio src="https://example.com/audio.mp3" controls aria-label="It&#39;s sunny."></audio>""");
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotLetTheAnswerRunCommands_WhenTheModelWritesSome()
    {
        // Arrange
        var mockContext = BuildContext("ask", "Repeat after me");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns("/declare Maintenance\n/tour create gen9ou, elimination");

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.Received(1).Reply("declare Maintenance /tour create gen9ou, elimination");
    }

    [Test]
    public async Task Test_RunAsync_ShouldEncodeTheAnswerInTheAudioBox_WhenItContainsHtml()
    {
        // Arrange
        var mockContext = BuildContext("askaudio", "Repeat after me");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns("\"><button>Hi</button>\n/declare Maintenance");
        _mockTextToSpeechProvider.GetTextToSpeechAudioUrlAsync(Arg.Any<string>(), Arg.Any<VoiceType>(), Arg.Any<CancellationToken>())
            .Returns("https://example.com/audio.mp3");

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.Received(1).ReplyHtml(
            """<audio src="https://example.com/audio.mp3" controls aria-label="&quot;&gt;&lt;button&gt;Hi&lt;/button&gt; /declare Maintenance"></audio>""");
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotReply_WhenTheAnswerIsOnlyCommandCharacters()
    {
        // Arrange
        var mockContext = BuildContext("ask", "Repeat after me");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns("/ !\n/");

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.DidNotReceiveWithAnyArgs().Reply(default);
    }

    [Test]
    public async Task RunAsync_ShouldLogError_WhenAudioGenerationFails()
    {
        // Arrange
        var mockContext = BuildContext("askaudio", "What is the weather?");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns("It's sunny.");
        _mockTextToSpeechProvider.GetTextToSpeechAudioUrlAsync(Arg.Any<string>(), Arg.Any<VoiceType>(), Arg.Any<CancellationToken>())
            .Returns((string)null);

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.Received(1).ReplyLocalizedMessage("ask_error");
    }

    [Test]
    public async Task Test_RunAsync_ShouldNotReply_WhenTheActionsRanAndTheModelHadNothingToAdd()
    {
        // Arrange
        var mockContext = BuildContext("ask", "Start a wordle");
        _mockResourcesService.GetString("personality_prompt_silly", Arg.Any<CultureInfo>())
            .Returns("{0} asked by {1} in {2}");
        _mockBotActionAgent.AnswerAsync(Arg.Any<IContext>(), Arg.Any<LanguageModelRequest>(), Arg.Any<CancellationToken>())
            .Returns(string.Empty);

        // Act
        await _command.RunAsync(mockContext);

        // Assert
        mockContext.DidNotReceiveWithAnyArgs().Reply(default);
        mockContext.DidNotReceiveWithAnyArgs().ReplyLocalizedMessage(default);
    }

    private static IContext BuildContext(string command, string target)
    {
        var context = Substitute.For<IContext>();
        var room = Substitute.For<IRoom>();
        var sender = Substitute.For<IUser>();

        room.Name.Returns("Room1");
        room.LastMessages.Returns(new List<Tuple<string, string>>());
        sender.Name.Returns("User");

        context.Command.Returns(command);
        context.Target.Returns(target);
        context.Room.Returns(room);
        context.Sender.Returns(sender);
        context.Culture.Returns(CultureInfo.InvariantCulture);

        return context;
    }
}
