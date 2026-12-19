using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.Google;

public class GeminiFunctionDeclarationDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("description")]
    public string Description { get; set; }

    [JsonPropertyName("parameters")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public JsonNode Parameters { get; set; }
}
