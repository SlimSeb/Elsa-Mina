using System.Text.Json.Serialization;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public sealed class TeamBuildingFixtureCase
{
    [JsonPropertyName("partial")]
    public List<TeamBuildingFixtureSlot> Partial { get; init; }

    [JsonPropertyName("slots")]
    public List<TeamBuildingFixtureSlot> Slots { get; init; }

    [JsonPropertyName("log_likelihood")]
    public double LogLikelihood { get; init; }

    [JsonPropertyName("spreads")]
    public List<TeamBuildingFixtureSpread> Spreads { get; init; }

    [JsonPropertyName("tokens")]
    public long[] Tokens { get; init; }

    [JsonPropertyName("win_probability")]
    public double WinProbability { get; init; }

    public override string ToString() =>
        Partial.Count == 0 ? "no core" : string.Join(", ", Partial.Select(slot => slot.Species));
}
