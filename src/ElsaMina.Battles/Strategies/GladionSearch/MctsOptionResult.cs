using System.Text.Json.Serialization;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// A root option's statistics: its visits and mean score, in [0, 1] from our side's view and relative to the root's
/// evaluation (0.5: as good as the root). The opponent's options are labeled as search_sim.js labels its actions.
/// </summary>
public sealed record MctsOptionResult(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("visits")] long Visits,
    [property: JsonPropertyName("score")] double Score);
