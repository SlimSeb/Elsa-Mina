using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

public class ChatCompletionsFunctionDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("parameters")]
    public JsonNode Parameters { get; set; }
}
