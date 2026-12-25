using System.Text.Json.Serialization;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public sealed class TeamBuildingFixtureSpread
{
    [JsonPropertyName("nature")]
    public string Nature { get; init; }

    [JsonPropertyName("evs")]
    public int[] EffortValues { get; init; }
}
