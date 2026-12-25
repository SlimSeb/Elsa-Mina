using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// A set Smogon's analyses recommend. Each move slot lists its options; stats are in the order HP, Atk, Def, SpA, SpD, Spe.
/// </summary>
public sealed class AnalysisSet
{
    [JsonPropertyName("moves")]
    public List<List<string>> Moves { get; init; } = [];

    [JsonPropertyName("items")]
    public List<string> Items { get; init; } = [];

    [JsonPropertyName("teras")]
    public List<string> Teras { get; init; } = [];

    [JsonPropertyName("abilities")]
    public List<string> Abilities { get; init; } = [];

    [JsonPropertyName("natures")]
    public List<string> Natures { get; init; } = [];

    [JsonPropertyName("evs")]
    public List<int[]> EffortValues { get; init; } = [];

    [JsonPropertyName("ivs")]
    public int?[] IndividualValues { get; init; }
}
