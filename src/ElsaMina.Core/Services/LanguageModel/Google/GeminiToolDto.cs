using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.Google;

public class GeminiToolDto
{
    [JsonPropertyName("functionDeclarations")]
    public List<GeminiFunctionDeclarationDto> FunctionDeclarations { get; set; }
}
