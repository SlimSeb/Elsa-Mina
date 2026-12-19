using System.Text.Json.Serialization;
using ElsaMina.Core.Services.LanguageModel.ChatCompletions;

namespace ElsaMina.Core.Services.LanguageModel.ZAi;

/// <summary>
/// A chat completions request with Z.ai's own thinking switch.
/// </summary>
public class ZAiRequestDto : ChatCompletionsRequestDto
{
    [JsonPropertyName("thinking")]
    public ZAiThinkingDto Thinking { get; set; }
}
