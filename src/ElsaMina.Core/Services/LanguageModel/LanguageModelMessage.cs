namespace ElsaMina.Core.Services.LanguageModel;

public class LanguageModelMessage
{
    public MessageRole Role { get; set; }
    public string Content { get; set; }

    /// <summary>
    /// The tools an <see cref="MessageRole.Agent"/> message called, sent back to the model with their results.
    /// </summary>
    public IReadOnlyList<LanguageModelToolCall> ToolCalls { get; set; }

    /// <summary>
    /// For a <see cref="MessageRole.Tool"/> message: the call it answers.
    /// </summary>
    public string ToolCallId { get; set; }

    /// <summary>
    /// For a <see cref="MessageRole.Tool"/> message: the name of the tool that was called.
    /// </summary>
    public string ToolName { get; set; }
}
