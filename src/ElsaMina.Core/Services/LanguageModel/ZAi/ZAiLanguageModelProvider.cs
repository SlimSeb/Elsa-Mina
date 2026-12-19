using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.LanguageModel.ChatCompletions;
using ElsaMina.Logging;

namespace ElsaMina.Core.Services.LanguageModel.ZAi;

/// <summary>
/// Z.ai (Zhipu) GLM models, through their OpenAI-compatible chat completions API.
/// </summary>
public abstract class ZAiLanguageModelProvider : ILanguageModelProvider
{
    private const string CHAT_COMPLETIONS_URL = "https://api.z.ai/api/paas/v4/chat/completions";

    // GLM models reason before answering unless told not to: much slower, for no gain in a chat
    private const string THINKING_DISABLED = "disabled";

    private readonly IHttpService _httpService;
    private readonly IConfiguration _configuration;

    protected ZAiLanguageModelProvider(IHttpService httpService, IConfiguration configuration)
    {
        _httpService = httpService;
        _configuration = configuration;
    }

    protected abstract string Model { get; }

    public virtual Task<string> AskLanguageModelAsync(string prompt, CancellationToken cancellationToken = default)
    {
        return AskLanguageModelAsync(new LanguageModelRequest
        {
            InputConversation = [new LanguageModelMessage { Role = MessageRole.User, Content = prompt }]
        }, cancellationToken);
    }

    public virtual async Task<string> AskLanguageModelAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await SendAsync(request, withTools: false, cancellationToken);
        return response?.Text;
    }

    public virtual Task<LanguageModelResponse> AskWithToolsAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        return SendAsync(request, withTools: true, cancellationToken);
    }

    private async Task<LanguageModelResponse> SendAsync(LanguageModelRequest request, bool withTools,
        CancellationToken cancellationToken)
    {
        var apiKey = _configuration.ZAiApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            Log.Error("Missing Z.ai API key");
            return null;
        }

        var chatCompletionsRequest = ChatCompletionsToolsMapper.BuildRequest(Model, request);
        var dto = new ZAiRequestDto
        {
            Model = chatCompletionsRequest.Model,
            Messages = chatCompletionsRequest.Messages,
            Tools = withTools ? chatCompletionsRequest.Tools : null,
            Thinking = new ZAiThinkingDto { Type = THINKING_DISABLED }
        };
        var headers = new Dictionary<string, string>
        {
            ["Authorization"] = $"Bearer {apiKey}"
        };
        var response = await _httpService.SendAsync<ChatCompletionsResponseDto>(
            HttpRequest.Post(CHAT_COMPLETIONS_URL).WithJsonBody(dto).WithHeaders(headers), cancellationToken);
        return ChatCompletionsToolsMapper.ReadResponse(response?.Data);
    }
}
