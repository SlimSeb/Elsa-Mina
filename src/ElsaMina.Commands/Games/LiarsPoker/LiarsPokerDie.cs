namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// One of the five dice of the board, under the cup or in the open.
/// </summary>
public sealed class LiarsPokerDie
{
    private const char FIRST_FACE_SYMBOL = '\u2680';

    public LiarsPokerDie(int number)
    {
        Number = number;
    }

    /// <summary>
    /// 1-based position on the board: what players name the die by when they roll it.
    /// </summary>
    public int Number { get; }

    /// <summary>
    /// The face it shows, or 0 while it was not rolled in this round.
    /// </summary>
    public int Value { get; set; }

    public bool IsHidden { get; set; }

    /// <summary>
    /// Each die can only be rolled once per turn.
    /// </summary>
    public bool IsRolledThisTurn { get; set; }

    public static string Symbol(int value) => ((char)(FIRST_FACE_SYMBOL + value - 1)).ToString();
}
