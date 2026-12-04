using System.Text.Json.Serialization;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// gladion-mcts's answer to one request: one result per state, or the error when it couldn't read the request.
/// </summary>
public sealed record MctsReply(
    [property: JsonPropertyName("results")] List<MctsStateResult> Results,
    [property: JsonPropertyName("error")] string Error);
