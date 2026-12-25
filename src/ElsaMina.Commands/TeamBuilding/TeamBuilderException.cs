namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A request that cannot be answered, with the localized message that says why.
/// </summary>
public sealed class TeamBuilderException : Exception
{
    public TeamBuilderException(string messageKey, params object[] arguments) : base(messageKey)
    {
        MessageKey = messageKey;
        Arguments = arguments;
    }

    public string MessageKey { get; }
    public object[] Arguments { get; }
}
