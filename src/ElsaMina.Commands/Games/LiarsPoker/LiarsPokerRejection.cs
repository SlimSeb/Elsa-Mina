namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Why a move was refused: the message to send back to the player who tried it.
/// </summary>
public sealed record LiarsPokerRejection(string MessageKey, params object[] Arguments);
