using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.Google;

public class GeminiFunctionResponseDto
{
    [JsonPropertyName("name")]
    public string Name { get; set; }

    [JsonPropertyName("response")]
    public Dictionary<string, string> Response { get; set; }
}
