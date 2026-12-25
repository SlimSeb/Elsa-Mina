using System.Text.Json.Serialization;

namespace ElsaMina.Commands.TeamBuilding.Data;

/// <summary>
/// A team people played, already as tokens: a team's win chance is its average against these.
/// </summary>
public sealed class ReferenceTeam
{
    [JsonPropertyName("species")]
    public List<string> Species { get; init; } = [];

    [JsonPropertyName("tokens")]
    public long[] Tokens { get; init; }

    /// <summary>
    /// This team's own average against the others.
    /// </summary>
    [JsonPropertyName("win_chance")]
    public double WinChance { get; init; }
}
