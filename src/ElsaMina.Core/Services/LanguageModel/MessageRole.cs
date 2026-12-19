namespace ElsaMina.Core.Services.LanguageModel;

public enum MessageRole
{
    User,
    Agent,

    /// <summary>
    /// The result of a tool the model called, sent back to it in the next request.
    /// </summary>
    Tool
}
