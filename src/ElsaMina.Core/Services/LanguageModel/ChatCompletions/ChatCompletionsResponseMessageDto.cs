using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

public class ChatCompletionsResponseMessageDto
{
    /// <summary>
    /// A string, or a list of chunks for models that also send their reasoning.
    /// </summary>
    [JsonPropertyName("content")]
    public JsonNode Content { get; set; }

    [JsonPropertyName("tool_calls")]
    public List<ChatCompletionsToolCallDto> ToolCalls { get; set; }
}
