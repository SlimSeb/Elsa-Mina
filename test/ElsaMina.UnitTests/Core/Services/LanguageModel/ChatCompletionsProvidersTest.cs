using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.LanguageModel.ChatCompletions;
using ElsaMina.Core.Services.LanguageModel.Mistral;
using ElsaMina.Core.Services.LanguageModel.OpenAi;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Services.LanguageModel;

public class ChatCompletionsProvidersTest
{
    private IHttpService _httpService;
    private IConfiguration _configuration;

    [SetUp]
    public void SetUp()
    {
        _httpService = Substitute.For<IHttpService>();
        _configuration = Substitute.For<IConfiguration>();
        _httpService.SendAsync<ChatCompletionsResponseDto>(Arg.Any<HttpRequest>(), Arg.Any<CancellationToken>())
            .Returns(new HttpResponse<ChatCompletionsResponseDto>
            {
                Data = new ChatCompletionsResponseDto
                {
                    Choices = [new ChatCompletionsChoiceDto { Message = new ChatCompletionsResponseMessageDto { Content = "Hi" } }]
                }
            });
    }

    [Test]
    public async Task Test_MistralAskWithToolsAsync_ShouldPostToMistral_WithItsKey()
    {
        // Arrange
        _configuration.MistralApiKey.Returns("mistral-key");
        var provider = new MistralSmallProvider(_httpService, _configuration);

        // Act
        var response = await provider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Text, Is.EqualTo("Hi"));
            await _httpService.Received(1).SendAsync<ChatCompletionsResponseDto>(
                Arg.Is<HttpRequest>(request => request.Uri == "https://api.mistral.ai/v1/chat/completions"
                                               && request.Headers["Authorization"] == "Bearer mistral-key"),
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_GptAskWithToolsAsync_ShouldPostToOpenAi_WithItsKey()
    {
        // Arrange
        _configuration.ChatGptApiKey.Returns("gpt-key");
        var provider = new GptMiniProvider(_httpService, _configuration);

        // Act
        var response = await provider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(response.Text, Is.EqualTo("Hi"));
            await _httpService.Received(1).SendAsync<ChatCompletionsResponseDto>(
                Arg.Is<HttpRequest>(request => request.Uri == "https://api.openai.com/v1/chat/completions"
                                               && request.Headers["Authorization"] == "Bearer gpt-key"),
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_AskWithToolsAsync_ShouldReturnNull_WhenTheKeyIsMissing()
    {
        // Arrange
        var mistralProvider = new MistralSmallProvider(_httpService, _configuration);
        var gptProvider = new GptMiniProvider(_httpService, _configuration);

        // Act
        var mistralResponse = await mistralProvider.AskWithToolsAsync(new LanguageModelRequest());
        var gptResponse = await gptProvider.AskWithToolsAsync(new LanguageModelRequest());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(mistralResponse, Is.Null);
            Assert.That(gptResponse, Is.Null);
        }
    }
}
