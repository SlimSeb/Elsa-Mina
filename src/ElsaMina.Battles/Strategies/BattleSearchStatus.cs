namespace ElsaMina.Battles.Strategies;

/// <summary>
/// How well the active strategy's search works.
/// </summary>
public enum BattleSearchStatus
{
    /// <summary>The strategy doesn't search.</summary>
    NotUsed,

    /// <summary>It searches as it should.</summary>
    Working,

    /// <summary>A deep search strategy whose engine is off: it plays the one-turn search.</summary>
    DeepSearchOff,

    /// <summary>A search strategy whose simulator is off: it plays the model alone.</summary>
    Off
}
