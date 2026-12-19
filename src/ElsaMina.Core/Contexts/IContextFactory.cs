namespace ElsaMina.Core.Contexts;

public interface IContextFactory
{
    IContext TryBuildContextFromReceivedMessage(string[] parts, string roomId = null);

    /// <summary>
    /// A context for <paramref name="command"/> <paramref name="target"/> sent by <paramref name="source"/>'s sender,
    /// where <paramref name="source"/> was sent: for running a command on someone's behalf. Null when the room is gone.
    /// </summary>
    IContext CreateCommandContext(IContext source, string command, string target);
}