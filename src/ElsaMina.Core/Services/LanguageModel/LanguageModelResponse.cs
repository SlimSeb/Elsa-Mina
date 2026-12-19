namespace ElsaMina.Core.Services.LanguageModel;

/// <summary>
/// The model's answer to a request with tools: text, tool calls, or both.
/// </summary>
public sealed class LanguageModelResponse
{
    public string Text { get; init; } = string.Empty;
    public IReadOnlyList<LanguageModelToolCall> ToolCalls { get; init; } = [];

    public bool IsEmpty => string.IsNullOrWhiteSpace(Text) && ToolCalls.Count == 0;
}
