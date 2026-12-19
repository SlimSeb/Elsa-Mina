using System.Text.Json.Nodes;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

/// <summary>
/// Requests with tools in the chat completions format that OpenAI and Mistral share.
/// </summary>
public static class ChatCompletionsToolsMapper
{
    private const string SYSTEM_ROLE = "system";
    private const string USER_ROLE = "user";
    private const string ASSISTANT_ROLE = "assistant";
    private const string TOOL_ROLE = "tool";
    private const string TEXT_CHUNK_TYPE = "text";

    public static ChatCompletionsRequestDto BuildRequest(string model, LanguageModelRequest request)
    {
        var messages = new List<ChatCompletionsRequestMessageDto>();
        if (!string.IsNullOrWhiteSpace(request.SystemPrompt))
        {
            messages.Add(new ChatCompletionsRequestMessageDto { Role = SYSTEM_ROLE, Content = request.SystemPrompt });
        }

        messages.AddRange((request.InputConversation ?? []).Where(message => message != null).Select(ToMessage));
        return new ChatCompletionsRequestDto
        {
            Model = model,
            Messages = messages,
            Tools = request.Tools is { Count: > 0 }
                ? request.Tools.Select(tool => new ChatCompletionsToolDto
                {
                    Function = new ChatCompletionsFunctionDto
                    {
                        Name = tool.Name,
                        Description = tool.Description,
                        Parameters = JsonNode.Parse(tool.ParametersJsonSchema)
                    }
                }).ToList()
                : null
        };
    }

    public static LanguageModelResponse ReadResponse(ChatCompletionsResponseDto response)
    {
        var message = response?.Choices?.FirstOrDefault()?.Message;
        if (message == null)
        {
            return null;
        }

        return new LanguageModelResponse
        {
            Text = ReadText(message.Content),
            ToolCalls = (message.ToolCalls ?? [])
                .Where(toolCall => toolCall.Function != null)
                .Select(toolCall => new LanguageModelToolCall
                {
                    Name = toolCall.Function.Name,
                    ArgumentsJson = ReadArguments(toolCall.Function.Arguments)
                })
                .ToList()
        };
    }

    private static ChatCompletionsRequestMessageDto ToMessage(LanguageModelMessage message)
    {
        return message.Role switch
        {
            MessageRole.Tool => new ChatCompletionsRequestMessageDto
            {
                Role = TOOL_ROLE,
                Content = message.Content,
                ToolCallId = message.ToolCallId
            },
            MessageRole.Agent => new ChatCompletionsRequestMessageDto
            {
                Role = ASSISTANT_ROLE,
                Content = message.Content ?? string.Empty,
                ToolCalls = message.ToolCalls is { Count: > 0 }
                    ? message.ToolCalls.Select(toolCall => new ChatCompletionsToolCallDto
                    {
                        Id = toolCall.Id,
                        Function = new ChatCompletionsToolCallFunctionDto
                        {
                            Name = toolCall.Name,
                            Arguments = JsonValue.Create(toolCall.ArgumentsJson)
                        }
                    }).ToList()
                    : null
            },
            _ => new ChatCompletionsRequestMessageDto { Role = USER_ROLE, Content = message.Content }
        };
    }

    // Trimmed: GLM models start their answers with a line break
    private static string ReadText(JsonNode content)
    {
        var text = content switch
        {
            JsonValue value when value.TryGetValue<string>(out var stringContent) => stringContent,
            JsonArray chunks => string.Concat(chunks
                .OfType<JsonObject>()
                .Where(chunk => chunk["type"]?.GetValue<string>() == TEXT_CHUNK_TYPE)
                .Select(chunk => chunk["text"]?.GetValue<string>() ?? string.Empty)),
            _ => string.Empty
        };
        return text.Trim();
    }

    private static string ReadArguments(JsonNode arguments)
    {
        // Invalid JSON is kept: the runner reports it to the model
        var json = arguments is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : arguments?.ToJsonString();
        return string.IsNullOrWhiteSpace(json) ? "{}" : json;
    }
}
