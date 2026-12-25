using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// A nature and the stats it raises and lowers.
/// </summary>
public sealed class NatureInfo
{
    [JsonPropertyName("name")]
    public string Name { get; init; }

    [JsonPropertyName("plus")]
    public string Plus { get; init; }

    [JsonPropertyName("minus")]
    public string Minus { get; init; }
}
