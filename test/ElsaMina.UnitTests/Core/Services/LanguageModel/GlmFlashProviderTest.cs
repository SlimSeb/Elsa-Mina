using System.Text.Json.Nodes;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.LanguageModel.ChatCompletions;
using ElsaMina.Core.Services.LanguageModel.ZAi;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Services.LanguageModel;

public class GlmFlashProviderTest
{
    private const string Z_AI_URL = "https://api.z.ai/api/paas/v4/chat/completions";

    private IHttpService _httpService;
    private IConfiguration _configuration;
    private GlmFlashProvider _provider;
    private HttpRequest _sentRequest;

    [SetUp]
    public void SetUp()
    {
        _httpService = Substitute.For<IHttpService>();
        _configuration = Substitute.For<IConfiguration>();
        _configuration.ZAiApiKey.Returns("zai-key");
        _sentRequest = null;
        RespondWith(new ChatCompletionsResponseMessageDto { Content = JsonValue.Create("Hi") });
        _provider = new GlmFlashProvider(_httpService, _configuration);
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldPostToZAi_WithItsKeyTheToolsAndThinkingDisabled()
    {
        // Arrange
        var request = new LanguageModelRequest
        {
            SystemPrompt = "You are Elsa.",
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "ash: hi" }],
            Tools = [new LanguageModelTool("list_games", "Lists the games.", """{"type":"object","properties":{}}""")]
        };

        // Act
        var response = await _provider.AskWithToolsAsync(request);

        // Assert
        var body = ReadSentBody();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Text, Is.EqualTo("Hi"));
            Assert.That(_sentRequest.Uri, Is.EqualTo(Z_AI_URL));
            Assert.That(_sentRequest.Headers["Authorization"], Is.EqualTo("Bearer zai-key"));
            Assert.That(body["model"]?.GetValue<string>(), Is.EqualTo("glm-4.5-flash"));
            Assert.That(body["thinking"]?["type"]?.GetValue<string>(), Is.EqualTo("disabled"));
            Assert.That(body["messages"]?[0]?["role"]?.GetValue<string>(), Is.EqualTo("system"));
            Assert.That(body["messages"]?[1]?["content"]?.GetValue<string>(), Is.EqualTo("ash: hi"));
            Assert.That(body["tools"]?[0]?["function"]?["name"]?.GetValue<string>(), Is.EqualTo("list_games"));
        }
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldReadTheToolCalls_WhenTheModelCallsAnAction()
    {
        // Arrange
        RespondWith(new ChatCompletionsResponseMessageDto
        {
            ToolCalls =
            [
                new ChatCompletionsToolCallDto
                {
                    Id = "call_-123",
                    Function = new ChatCompletionsToolCallFunctionDto
                    {
                        Name = "start_game",
                        Arguments = JsonValue.Create("""{"game":"wordle"}""")
                    }
                }
            ]
        });

        // Act
        var response = await _provider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.ToolCalls, Has.Count.EqualTo(1));
            Assert.That(response.ToolCalls[0].Name, Is.EqualTo("start_game"));
            Assert.That(response.ToolCalls[0].ArgumentsJson, Is.EqualTo("""{"game":"wordle"}"""));
        }
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldSendNoTools_WhenAskedForText()
    {
        // Arrange
        var request = new LanguageModelRequest
        {
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = "hi" }],
            Tools = [new LanguageModelTool("list_games", "Lists the games.", """{"type":"object","properties":{}}""")]
        };

        // Act
        var answer = await _provider.AskLanguageModelAsync(request);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo("Hi"));
            Assert.That(ReadSentBody().ContainsKey("tools"), Is.False);
        }
    }

    [Test]
    public async Task Test_AskLanguageModelAsync_ShouldSendThePromptAsTheUsersMessage_WhenGivenAPrompt()
    {
        // Act
        var answer = await _provider.AskLanguageModelAsync("Say hi");

        // Assert
        var messages = ReadSentBody()["messages"]?.AsArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(answer, Is.EqualTo("Hi"));
            Assert.That(messages, Has.Count.EqualTo(1));
            Assert.That(messages?[0]?["role"]?.GetValue<string>(), Is.EqualTo("user"));
            Assert.That(messages?[0]?["content"]?.GetValue<string>(), Is.EqualTo("Say hi"));
        }
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public async Task Test_AskWithToolsAsync_ShouldReturnNullWithoutCallingZAi_WhenTheKeyIsMissing(string apiKey)
    {
        // Arrange
        _configuration.ZAiApiKey.Returns(apiKey);

        // Act
        var response = await _provider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response, Is.Null);
            await _httpService.DidNotReceive().SendAsync<ChatCompletionsResponseDto>(Arg.Any<HttpRequest>(),
                Arg.Any<CancellationToken>());
        }
    }

    private void RespondWith(ChatCompletionsResponseMessageDto message)
    {
        _httpService.SendAsync<ChatCompletionsResponseDto>(Arg.Do<HttpRequest>(request => _sentRequest = request),
                Arg.Any<CancellationToken>())
            .Returns(new HttpResponse<ChatCompletionsResponseDto>
            {
                Data = new ChatCompletionsResponseDto { Choices = [new ChatCompletionsChoiceDto { Message = message }] }
            });
    }

    private JsonObject ReadSentBody()
    {
        var json = _sentRequest.Body.CreateContent().ReadAsStringAsync().GetAwaiter().GetResult();
        return JsonNode.Parse(json)?.AsObject();
    }
}
