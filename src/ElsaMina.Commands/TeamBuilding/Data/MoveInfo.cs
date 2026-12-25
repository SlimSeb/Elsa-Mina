using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// A move's name, category, and the attacking stat its damage uses (null when it uses none).
/// </summary>
public sealed class MoveInfo
{
    [JsonPropertyName("name")]
    public string Name { get; init; }

    [JsonPropertyName("category")]
    public string Category { get; init; }

    [JsonPropertyName("attack_stat")]
    public string AttackStat { get; init; }
}
