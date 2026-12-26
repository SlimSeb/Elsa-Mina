namespace ElsaMina.Commands.Games.LiarsPoker;

public static class LiarsPokerConstants
{
    public const int MIN_PLAYERS = 2;
    public const int MAX_PLAYERS = 8;

    public const int DICE_COUNT = 5;
    public const int FACE_COUNT = 6;

    /// <summary>
    /// Points that eliminate a player, unless the start command sets another limit.
    /// </summary>
    public const int DEFAULT_MAX_POINTS = 5;

    public const int HIGHEST_MAX_POINTS = 10;

    /// <summary>
    /// Throws a player gets to make five 6s after accepting that announcement.
    /// </summary>
    public const int LAST_STAND_THROWS = 5;

    /// <summary>
    /// A die face in the templates. The face is a single character, so the size is the font's.
    /// </summary>
    public const string DIE_STYLE = "display:inline-block;width:34px;height:34px;line-height:32px;margin:1px;" +
                                    "text-align:center;font-size:34px;color:#111;background:#f3f0e8;border-radius:6px";

    public const string HIDDEN_DIE_STYLE = "display:inline-block;width:34px;height:34px;line-height:34px;margin:1px;" +
                                           "text-align:center;font-size:20px;font-weight:bold;color:#ece7f2;" +
                                           "background:#8a6d3b;border-radius:6px";

    public const string SMALL_DIE_STYLE = "display:inline-block;width:24px;height:24px;line-height:22px;margin:1px;" +
                                          "text-align:center;font-size:24px;color:#111;background:#f3f0e8;" +
                                          "border-radius:4px;vertical-align:middle";

    public static readonly TimeSpan TURN_TIMEOUT = TimeSpan.FromSeconds(60);

    /// <summary>
    /// How much time must remain on a player's turn when they are warned by PM that they risk timing out.
    /// </summary>
    public static readonly TimeSpan TURN_TIMEOUT_WARNING_REMAINING = TimeSpan.FromSeconds(30);
}
