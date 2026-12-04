namespace ElsaMina.BattleAssistant;

/// <summary>
/// How a strategy the panel shows chooses.
/// </summary>
public enum StrategyKind
{
    /// <summary>The deep search: poke-engine's MCTS chooses among the one-turn search's candidates.</summary>
    Deep,

    /// <summary>The one-turn search on Showdown's simulator, scored by the model.</summary>
    Search,

    /// <summary>A model alone: its policy.</summary>
    Model
}
