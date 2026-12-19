using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.Google;

public class GeminiFunctionCallDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("args")]
    public JsonNode Args { get; set; }
}
