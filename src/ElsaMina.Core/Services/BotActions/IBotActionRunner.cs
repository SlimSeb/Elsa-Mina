using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.LanguageModel;

namespace ElsaMina.Core.Services.BotActions;

/// <summary>
/// Turns the model's tool calls into the registered <see cref="IBotAction"/>s, run with the rights of the user who
/// asked: the model only names an action, it never grants one.
/// </summary>
public interface IBotActionRunner
{
    /// <summary>
    /// The actions <paramref name="context"/>'s sender may use, as tools for the model.
    /// </summary>
    IReadOnlyList<LanguageModelTool> GetToolsFor(IContext context);

    /// <summary>
    /// Runs the call for <paramref name="context"/>'s sender, or keeps it for -confirm when its action asks for it.
    /// Returns what happened, for the model. Never throws, except when cancelled.
    /// </summary>
    Task<string> RunAsync(IContext context, LanguageModelToolCall toolCall,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs the action <paramref name="context"/>'s sender has waiting for confirmation in this room. Null when there
    /// is none (or it expired).
    /// </summary>
    Task<string> ConfirmAsync(IContext context, CancellationToken cancellationToken = default);
}
