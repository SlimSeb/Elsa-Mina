namespace ElsaMina.Core.Services.BotActions;

/// <summary>
/// An action waiting for its sender's -confirm.
/// </summary>
public sealed record PendingBotAction(string ActionName, string ArgumentsJson, DateTime ExpiresAt);
