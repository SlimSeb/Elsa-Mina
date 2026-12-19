using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ZAi;

public class ZAiThinkingDto
{
    [JsonPropertyName("type")]
    public string Type { get; set; }
}
