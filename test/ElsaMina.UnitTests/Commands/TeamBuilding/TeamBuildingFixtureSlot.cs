using System.Text.Json.Serialization;
using ElsaMina.Commands.TeamBuilding;
using ElsaMina.Core.Utils;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public sealed class TeamBuildingFixtureSlot
{
    [JsonPropertyName("species")]
    public string Species { get; init; }

    [JsonPropertyName("item")]
    public string Item { get; init; }

    [JsonPropertyName("ability")]
    public string Ability { get; init; }

    [JsonPropertyName("tera")]
    public string Tera { get; init; }

    [JsonPropertyName("moves")]
    public List<string> Moves { get; init; }

    public TeamSlot ToSlot() => new()
    {
        Species = Species.ToLowerAlphaNum(), Item = Item, Ability = Ability, Tera = Tera, Moves = [..Moves]
    };
}
