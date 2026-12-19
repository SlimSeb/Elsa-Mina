using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.LanguageModel.Google;

public class CandidatePart
{
    [JsonPropertyName("text")]
    public string Text { get; set; }

    [JsonPropertyName("functionCall")]
    public GeminiFunctionCallDto FunctionCall { get; set; }

    [JsonPropertyName("thoughtSignature")]
    public string ThoughtSignature { get; set; }

    /// <summary>
    /// Whether the part is a summary of the model's thoughts, not part of its answer.
    /// </summary>
    [JsonPropertyName("thought")]
    public bool? Thought { get; set; }
}
