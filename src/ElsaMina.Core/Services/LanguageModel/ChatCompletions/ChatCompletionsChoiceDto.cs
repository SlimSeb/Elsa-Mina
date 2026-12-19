using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.ChatCompletions;

public class ChatCompletionsChoiceDto
{
    [JsonPropertyName("message")]
    public ChatCompletionsResponseMessageDto Message { get; set; }
}
