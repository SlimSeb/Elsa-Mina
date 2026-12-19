using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

public class ChatCompletionsResponseDto
{
    [JsonPropertyName("choices")]
    public List<ChatCompletionsChoiceDto> Choices { get; set; }
}
