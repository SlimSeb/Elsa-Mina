namespace ElsaMina.Commands.Games.LiarsPoker;

public enum LiarsPokerPhase
{
    Lobby,

    /// <summary>
    /// The starter of the round rolls the five dice, then makes the first announcement.
    /// </summary>
    Opening,

    /// <summary>
    /// The player who receives the board accepts the announcement or calls its author a liar.
    /// </summary>
    Deciding,

    /// <summary>
    /// The hand was accepted: its new owner may roll dice again, and has to announce higher.
    /// </summary>
    Rolling,

    Finished
}
