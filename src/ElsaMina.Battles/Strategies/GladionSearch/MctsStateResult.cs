using System.Text.Json.Serialization;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// One state's search: the iterations run and their time, each of our candidates' root statistics (null for one the
/// engine can't play there) and the opponent's; or the error when the state couldn't be built (an id poke-engine
/// doesn't know...).
/// </summary>
public sealed record MctsStateResult(
    [property: JsonPropertyName("iterations")] long Iterations,
    [property: JsonPropertyName("ms")] double Milliseconds,
    [property: JsonPropertyName("candidates")] List<MctsOptionResult> Candidates,
    [property: JsonPropertyName("opponent")] List<MctsOptionResult> Opponent,
    [property: JsonPropertyName("error")] string Error);
