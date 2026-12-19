using System.Text.Json.Nodes;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Logging;

namespace ElsaMina.Core.Services.LanguageModel.Google;

public abstract class GeminiLanguageModelProvider : ILanguageModelProvider
{
    private const string USER_ROLE = "user";
    private const string MODEL_ROLE = "model";
    private const string FUNCTION_RESULT_KEY = "result";
    private const string BASE_URL =
        "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent";

    private readonly IConfiguration _configuration;
    private readonly IHttpService _httpService;

    protected GeminiLanguageModelProvider(IConfiguration configuration, IHttpService httpService)
    {
        _configuration = configuration;
        _httpService = httpService;
    }
    
    protected abstract string Model { get; }
    private string Url => string.Format(BASE_URL, Model);

    public virtual async Task<string> AskLanguageModelAsync(string prompt, CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration.GeminiApiKey;
        if (string.IsNullOrEmpty(apiKey))
        {
            Log.Error("Missing Gemini API key");
            return null;
        }

        var headers = new Dictionary<string, string>
        {
            ["x-goog-api-key"] = apiKey
        };

        GeminiRequestDto requestDto = new();
        requestDto.Contents ??= [];
        requestDto.Contents.Add(new Content
        {
            Role = "user",
            Parts = [new ContentPart { Text = prompt }]
        });

        Log.Information("Making request to Gemini with prompt: {0}", prompt);
        var response = await _httpService.SendAsync<GeminiResponseDto>(
            HttpRequest.Post(Url).WithJsonBody(requestDto).WithHeaders(headers), cancellationToken);

        return response.Data?.Candidates?.FirstOrDefault()?.Content?.Parts.FirstOrDefault()?.Text ?? string.Empty;
    }

    public virtual async Task<string> AskLanguageModelAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration.GeminiApiKey;
        if (string.IsNullOrEmpty(apiKey))
        {
            Log.Error("Missing Gemini API key");
            return null;
        }

        var headers = new Dictionary<string, string>
        {
            ["x-goog-api-key"] = apiKey
        };

        GeminiRequestDto requestDto = new();
        if (!string.IsNullOrEmpty(request.SystemPrompt))
        {
            requestDto.SystemInstruction = new SystemInstruction
            {
                Parts = [new InstructionPart { Text = request.SystemPrompt }]
            };
        }

        foreach (var message in request.InputConversation ?? [])
        {
            requestDto.Contents ??= [];
            var role = message.Role switch
            {
                MessageRole.Agent => "model",
                MessageRole.User => "user",
                _ => "user"
            };
            requestDto.Contents.Add(new Content
            {
                Role = role,
                Parts = [new ContentPart { Text = message.Content }]
            });
        }

        var response =
            await _httpService.SendAsync<GeminiResponseDto>(
                HttpRequest.Post(Url).WithJsonBody(requestDto).WithHeaders(headers), cancellationToken);

        return response.Data?.Candidates?.FirstOrDefault()?.Content?.Parts.FirstOrDefault()?.Text ?? string.Empty;
    }

    public virtual async Task<LanguageModelResponse> AskWithToolsAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration.GeminiApiKey;
        if (string.IsNullOrEmpty(apiKey))
        {
            Log.Error("Missing Gemini API key");
            return null;
        }

        var requestDto = new GeminiRequestDto { Contents = BuildContents(request.InputConversation) };
        if (!string.IsNullOrEmpty(request.SystemPrompt))
        {
            requestDto.SystemInstruction = new SystemInstruction
            {
                Parts = [new InstructionPart { Text = request.SystemPrompt }]
            };
        }

        if (request.Tools is { Count: > 0 })
        {
            requestDto.Tools =
            [
                new GeminiToolDto
                {
                    FunctionDeclarations = request.Tools.Select(tool => new GeminiFunctionDeclarationDto
                    {
                        Name = tool.Name,
                        Description = tool.Description,
                        Parameters = ReadParameters(tool.ParametersJsonSchema)
                    }).ToList()
                }
            ];
        }

        var headers = new Dictionary<string, string>
        {
            ["x-goog-api-key"] = apiKey
        };
        var response = await _httpService.SendAsync<GeminiResponseDto>(
            HttpRequest.Post(Url).WithJsonBody(requestDto).WithHeaders(headers), cancellationToken);

        var parts = response.Data?.Candidates?.FirstOrDefault()?.Content?.Parts ?? [];
        return new LanguageModelResponse
        {
            Text = string.Concat(parts.Where(part => part.Thought != true).Select(part => part.Text ?? string.Empty)),
            ToolCalls = parts
                .Where(part => part.FunctionCall != null)
                .Select(part => new LanguageModelToolCall
                {
                    Name = part.FunctionCall.Name,
                    ArgumentsJson = part.FunctionCall.Args?.ToJsonString() ?? "{}",
                    Signature = part.ThoughtSignature
                })
                .ToList()
        };
    }

    /// <summary>
    /// The conversation as Gemini contents: tool calls go in the model's turn, their results in a user turn (one for
    /// the results of the same turn).
    /// </summary>
    /// <summary>
    /// The schema of an action's arguments, left out when it takes none: Gemini has refused an object schema
    /// without properties.
    /// </summary>
    private static JsonNode ReadParameters(string parametersJsonSchema)
    {
        var schema = JsonNode.Parse(parametersJsonSchema);
        return schema?["properties"] is JsonObject { Count: > 0 } ? schema : null;
    }

    private static List<Content> BuildContents(IEnumerable<LanguageModelMessage> conversation)
    {
        var contents = new List<Content>();
        foreach (var message in conversation ?? [])
        {
            switch (message.Role)
            {
                case MessageRole.Tool:
                    var resultPart = new ContentPart
                    {
                        FunctionResponse = new GeminiFunctionResponseDto
                        {
                            Name = message.ToolName,
                            Response = new Dictionary<string, string> { [FUNCTION_RESULT_KEY] = message.Content }
                        }
                    };
                    var previous = contents.LastOrDefault();
                    if (previous != null && previous.Parts.All(part => part.FunctionResponse != null))
                    {
                        previous.Parts.Add(resultPart);
                    }
                    else
                    {
                        contents.Add(new Content { Role = USER_ROLE, Parts = [resultPart] });
                    }

                    break;
                case MessageRole.Agent:
                    var parts = new List<ContentPart>();
                    if (!string.IsNullOrEmpty(message.Content))
                    {
                        parts.Add(new ContentPart { Text = message.Content });
                    }

                    parts.AddRange((message.ToolCalls ?? []).Select(toolCall => new ContentPart
                    {
                        FunctionCall = new GeminiFunctionCallDto
                        {
                            Name = toolCall.Name,
                            Args = JsonNode.Parse(toolCall.ArgumentsJson)
                        },
                        ThoughtSignature = toolCall.Signature
                    }));
                    if (parts.Count > 0)
                    {
                        contents.Add(new Content { Role = MODEL_ROLE, Parts = parts });
                    }

                    break;
                default:
                    contents.Add(new Content { Role = USER_ROLE, Parts = [new ContentPart { Text = message.Content }] });
                    break;
            }
        }

        return contents;
    }
}
