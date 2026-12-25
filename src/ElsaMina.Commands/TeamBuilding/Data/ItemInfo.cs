using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// An item's name, and whether it locks its holder into one move.
/// </summary>
public sealed class ItemInfo
{
    [JsonPropertyName("name")]
    public string Name { get; init; }

    [JsonPropertyName("choice")]
    public bool IsChoice { get; init; }
}
