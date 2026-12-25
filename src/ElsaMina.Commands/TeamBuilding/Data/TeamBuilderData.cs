using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// teambuilder_data.json: the rules, usage and reference teams around the networks (tools/teambuilder/export_bot.py).
/// </summary>
public sealed class TeamBuilderData
{
    [JsonPropertyName("data_version")]
    public int DataVersion { get; init; }

    [JsonPropertyName("format")]
    public string Format { get; init; }

    [JsonPropertyName("usage_month")]
    public string UsageMonth { get; init; }

    [JsonPropertyName("species")]
    public Dictionary<string, SpeciesData> Species { get; init; } = [];

    [JsonPropertyName("canonical")]
    public Dictionary<string, string> Canonical { get; init; } = [];

    [JsonPropertyName("banned_species")]
    public HashSet<string> BannedSpecies { get; init; } = [];

    [JsonPropertyName("moves")]
    public Dictionary<string, MoveInfo> Moves { get; init; } = [];

    [JsonPropertyName("items")]
    public Dictionary<string, ItemInfo> Items { get; init; } = [];

    [JsonPropertyName("abilities")]
    public Dictionary<string, string> Abilities { get; init; } = [];

    [JsonPropertyName("natures")]
    public Dictionary<string, NatureInfo> Natures { get; init; } = [];

    [JsonPropertyName("opponents")]
    public List<ReferenceTeam> Opponents { get; init; } = [];
}
