namespace ElsaMina.Battles.Telemetry;

/// <summary>
/// What a Gladion strategy's decision came from: a search variant that plays below its level shows here.
/// </summary>
public enum BattleDecisionSource
{
    /// <summary>The model alone, as its strategy asks.</summary>
    Model,

    /// <summary>The one-turn search, as its strategy asks.</summary>
    OneTurnSearch,

    /// <summary>The deep search.</summary>
    DeepSearch,

    /// <summary>The one-turn search in a deep search strategy: the engine is off, failed or had too little time.</summary>
    DeepSearchFallback,

    /// <summary>The model in a search strategy, with nothing to search (a forced switch, a single candidate).</summary>
    NothingToSearch,

    /// <summary>The model in a search strategy: the search failed or ran out of time.</summary>
    SearchFailed,

    /// <summary>The model in a search strategy: Showdown's simulator is off.</summary>
    SearchUnavailable,

    /// <summary>The damage calc: the model could not play this decision.</summary>
    DamageCalc
}
