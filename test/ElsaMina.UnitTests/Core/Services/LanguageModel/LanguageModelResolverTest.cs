using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.LanguageModel.Google;
using ElsaMina.Core.Services.LanguageModel.Mistral;
using ElsaMina.Core.Services.LanguageModel.OpenAi;
using ElsaMina.Core.Services.LanguageModel.ZAi;
using ElsaMina.Core.Services.Telemetry;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Core.Services.LanguageModel;

[TestFixture]
public class LanguageModelResolverTest
{
    private IConfiguration _configuration;
    private GptMiniProvider _gptProvider;
    private GeminiFlashProvider _geminiProvider;
    private GlmFlashProvider _glmProvider;
    private MistralSmallProvider _mistralProvider;
    private ITelemetryService _telemetryService;
    private LanguageModelResolver _resolver;

    [SetUp]
    public void SetUp()
    {
        _configuration = Substitute.For<IConfiguration>();

        _gptProvider = Substitute.ForPartsOf<GptMiniProvider>(null, _configuration);
        _geminiProvider = Substitute.ForPartsOf<GeminiFlashProvider>(_configuration, null);
        _mistralProvider = Substitute.ForPartsOf<MistralSmallProvider>(null, _configuration);
        _glmProvider = Substitute.ForPartsOf<GlmFlashProvider>(null, _configuration);

        _telemetryService = Substitute.For<ITelemetryService>();
        _resolver = new LanguageModelResolver(_configuration,
            new Lazy<GeminiFlashProvider>(() => _geminiProvider),
            new Lazy<GlmFlashProvider>(() => _glmProvider),
            new Lazy<MistralSmallProvider>(() => _mistralProvider),
            new Lazy<GptMiniProvider>(() => _gptProvider), _telemetryService);
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldRecordEachProvidersOutcome_WhenItFallsBack()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns("gemini-key");
        _configuration.MistralApiKey.Returns("mistral-key");
        _configuration.ChatGptApiKey.Returns("gpt-key");
        _geminiProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("down"));
        _mistralProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>()).Returns("");
        _gptProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>()).Returns("hi");

        // Act
        await _resolver.AskLanguageModelAsync("hello");

        // Assert
        Received.InOrder(() =>
        {
            _telemetryService.RecordLanguageModelRequest(Arg.Any<string>(), "failed", Arg.Any<double>());
            _telemetryService.RecordLanguageModelRequest(Arg.Any<string>(), "empty", Arg.Any<double>());
            _telemetryService.RecordLanguageModelRequest(Arg.Any<string>(), "ok", Arg.Any<double>());
        });
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldReturnNull_WhenNoApiKeysConfigured()
    {
        // Arrange
        _configuration.ChatGptApiKey.Returns(string.Empty);
        _configuration.GeminiApiKey.Returns(string.Empty);
        _configuration.MistralApiKey.Returns(string.Empty);

        // Act
        var result = await _resolver.AskLanguageModelAsync("hello");

        // Assert
        Assert.That(result, Is.Null);
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldCallGeminiFirst_WhenGeminiKeyIsConfigured()
    {
        // Arrange
        _configuration.ChatGptApiKey.Returns("gpt-key");
        _configuration.GeminiApiKey.Returns("gemini-key");

        _geminiProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .Returns("gemini response");

        // Act
        var result = await _resolver.AskLanguageModelAsync("hello");

        // Assert
        Assert.That(result, Is.EqualTo("gemini response"));
        await _geminiProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
        await _gptProvider.DidNotReceive().AskLanguageModelAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldFallbackToMistral_WhenGeminiFails()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns("gemini-key");
        _configuration.MistralApiKey.Returns("mistral-key");

        _geminiProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Gemini failed"));
        _mistralProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .Returns("mistral response");

        // Act
        var result = await _resolver.AskLanguageModelAsync("hello");

        // Assert
        Assert.That(result, Is.EqualTo("mistral response"));
        await _geminiProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
        await _mistralProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldTryZAiBeforeMistral_WhenGeminiFails()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns("gemini-key");
        _configuration.ZAiApiKey.Returns("zai-key");
        _configuration.MistralApiKey.Returns("mistral-key");
        var request = new LanguageModelRequest();
        var expected = new LanguageModelResponse { Text = "glm response" };
        _geminiProvider.AskWithToolsAsync(request, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Gemini failed"));
        _glmProvider.AskWithToolsAsync(request, Arg.Any<CancellationToken>()).Returns(expected);

        // Act
        var response = await _resolver.AskWithToolsAsync(request);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response, Is.SameAs(expected));
            await _mistralProvider.DidNotReceive().AskWithToolsAsync(Arg.Any<LanguageModelRequest>(),
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldFallbackToMistral_WhenGeminiAndZAiFail()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns("gemini-key");
        _configuration.ZAiApiKey.Returns("zai-key");
        _configuration.MistralApiKey.Returns("mistral-key");
        _geminiProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("Gemini failed"));
        _glmProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("429 overloaded"));
        _mistralProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .Returns("mistral response");

        // Act
        var result = await _resolver.AskLanguageModelAsync("hello");

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("mistral response"));
            await _glmProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldFallbackToGpt_WhenGeminiAndMistralFail()
    {
        // Arrange
        _configuration.ChatGptApiKey.Returns("gpt-key");
        _configuration.GeminiApiKey.Returns("gemini-key");
        _configuration.MistralApiKey.Returns("mistral-key");

        _geminiProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .Returns(string.Empty);
        _mistralProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .ThrowsAsync(new Exception("Mistral error"));
        _gptProvider.AskLanguageModelAsync("hello", Arg.Any<CancellationToken>())
            .Returns("gpt response");

        // Act
        var result = await _resolver.AskLanguageModelAsync("hello");

        // Assert
        Assert.That(result, Is.EqualTo("gpt response"));
        await _geminiProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
        await _mistralProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
        await _gptProvider.Received(1).AskLanguageModelAsync("hello", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_WithRequest_ShouldForwardToProvider()
    {
        // Arrange
        _configuration.ChatGptApiKey.Returns("gpt-key");
        var request = new LanguageModelRequest
        {
            SystemPrompt = "System prompt",
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "Hi" }]
        };

        _gptProvider.AskLanguageModelAsync(request, Arg.Any<CancellationToken>())
            .Returns("conversation response");

        // Act
        var result = await _resolver.AskLanguageModelAsync(request);

        // Assert
        Assert.That(result, Is.EqualTo("conversation response"));
        await _gptProvider.Received(1).AskLanguageModelAsync(request, Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldFallBackToTheNextProvider_WhenTheFirstAnswersNothing()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns("gemini-key");
        _configuration.MistralApiKey.Returns("mistral-key");
        var request = new LanguageModelRequest();
        var expected = new LanguageModelResponse { ToolCalls = [new LanguageModelToolCall { Name = "start_game" }] };
        _geminiProvider.AskWithToolsAsync(request, Arg.Any<CancellationToken>()).Returns(new LanguageModelResponse());
        _mistralProvider.AskWithToolsAsync(request, Arg.Any<CancellationToken>()).Returns(expected);

        // Act
        var response = await _resolver.AskWithToolsAsync(request);

        // Assert
        Assert.That(response, Is.SameAs(expected));
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldReturnNull_WhenEveryProviderFails()
    {
        // Arrange
        _configuration.GeminiApiKey.Returns("gemini-key");
        var request = new LanguageModelRequest();
        _geminiProvider.AskWithToolsAsync(request, Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("down"));

        // Act
        var response = await _resolver.AskWithToolsAsync(request);

        // Assert
        Assert.That(response, Is.Null);
    }
}
