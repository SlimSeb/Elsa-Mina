using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

public class ChatCompletionsToolCallFunctionDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    /// <summary>
    /// A JSON object written as a string (OpenAI, Mistral), or the object itself (some Mistral models).
    /// </summary>
    [JsonPropertyName("arguments")]
    public JsonNode Arguments { get; set; }
}
