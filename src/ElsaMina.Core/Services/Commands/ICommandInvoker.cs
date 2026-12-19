using ElsaMina.Core.Contexts;

namespace ElsaMina.Core.Services.Commands;

/// <summary>
/// Runs a command on behalf of the sender of another one, with the same checks as when they type it.
/// </summary>
public interface ICommandInvoker
{
    /// <summary>
    /// Runs <paramref name="command"/> <paramref name="target"/> as <paramref name="context"/>'s sender, where they
    /// sent <paramref name="context"/>. False when they may not run it there (it then sends nothing).
    /// </summary>
    Task<bool> TryInvokeAsync(IContext context, string command, string target,
        CancellationToken cancellationToken = default);
}
