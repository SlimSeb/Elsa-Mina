using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Core.Services.BotActions;

/// <summary>
/// Something the bot can do or look up when a user asks in natural language (-ask): the language model picks the
/// action and fills its arguments, the bot checks the sender may use it and runs it. Each feature registers its own
/// with <c>RegisterBotAction</c>; an action is a singleton, like a command.
/// </summary>
public interface IBotAction
{
    /// <summary>
    /// snake_case, unique: what the model calls.
    /// </summary>
    string Name { get; }

    /// <summary>
    /// What the model reads to choose the action: what it does, when to use it and when not to.
    /// </summary>
    string Description { get; }

    /// <summary>
    /// The JSON Schema of the arguments, an object. Stick to type, properties, required, enum, description, items,
    /// minimum and maximum, which every provider takes.
    /// </summary>
    string ParametersJsonSchema { get; }

    Rank RequiredRank { get; }

    /// <summary>
    /// When true, only whitelisted users may use the action, whatever their rank.
    /// </summary>
    bool IsWhitelistOnly => false;

    /// <summary>
    /// When true, the action only runs once the sender confirms it with -confirm.
    /// </summary>
    bool RequiresConfirmation { get; }

    /// <summary>
    /// Runs the action for <paramref name="context"/>'s sender and describes what happened, in English, for the
    /// model, which tells the user.
    /// </summary>
    Task<string> ExecuteAsync(IContext context, JsonElement arguments, CancellationToken cancellationToken = default);
}
