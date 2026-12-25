using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// What a species may hold. Items, Tera types and moves map a token to what is added to its logit: one that is absent is not allowed.
/// </summary>
public sealed class SpeciesData
{
    [JsonPropertyName("name")]
    public string Name { get; init; }

    [JsonPropertyName("number")]
    public int Number { get; init; }

    [JsonPropertyName("token")]
    public long Token { get; init; }

    [JsonPropertyName("generated")]
    public bool IsGenerated { get; init; }

    [JsonPropertyName("items")]
    public Dictionary<int, float> Items { get; init; } = [];

    [JsonPropertyName("teras")]
    public Dictionary<int, float> Teras { get; init; } = [];

    [JsonPropertyName("moves")]
    public Dictionary<int, float> Moves { get; init; } = [];

    [JsonPropertyName("all_moves")]
    public HashSet<string> AllMoves { get; init; } = [];

    [JsonPropertyName("required_item")]
    public string RequiredItem { get; init; }

    [JsonPropertyName("required_tera")]
    public string RequiredTera { get; init; }

    [JsonPropertyName("abilities")]
    public Dictionary<string, double> Abilities { get; init; } = [];

    [JsonPropertyName("analyses")]
    public List<AnalysisSet> Analyses { get; init; } = [];

    [JsonPropertyName("spreads")]
    public Dictionary<string, double> Spreads { get; init; } = [];

    [JsonPropertyName("event_ivs")]
    public int[] EventIndividualValues { get; init; }
}
