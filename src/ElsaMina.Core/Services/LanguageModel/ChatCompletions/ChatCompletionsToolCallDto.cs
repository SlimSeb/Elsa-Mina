using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

public class ChatCompletionsToolCallDto
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; } = "function";

    [JsonPropertyName("function")]
    public ChatCompletionsToolCallFunctionDto Function { get; set; }
}
