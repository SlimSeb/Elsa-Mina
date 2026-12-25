using System.Text.Json.Serialization;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

/// <summary>
/// What Python answers at temperature 0 (tools/teambuilder/export_bot.py --fixtures).
/// </summary>
public sealed class TeamBuildingFixture
{
    [JsonPropertyName("cases")]
    public List<TeamBuildingFixtureCase> Cases { get; init; }
}
