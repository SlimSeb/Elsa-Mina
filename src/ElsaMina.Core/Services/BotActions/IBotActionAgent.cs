using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.LanguageModel;

namespace ElsaMina.Core.Services.BotActions;

/// <summary>
/// Answers a conversation with the language model, letting it call the actions <see cref="IContext.Sender"/> may use
/// and reading their results, until it answers in text.
/// </summary>
public interface IBotActionAgent
{
    /// <summary>
    /// The model's answer; empty when it ran actions and had nothing to add, null when it could not be reached.
    /// </summary>
    Task<string> AnswerAsync(IContext context, LanguageModelRequest request,
        CancellationToken cancellationToken = default);
}
