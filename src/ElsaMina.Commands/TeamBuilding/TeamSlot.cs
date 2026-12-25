namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// One Pokémon of a team, in Showdown ids. Null, or fewer than four moves, means unknown.
/// </summary>
public sealed class TeamSlot
{
    public string Species { get; set; }
    public string Item { get; set; }
    public string Ability { get; set; }
    public string Tera { get; set; }
    public List<string> Moves { get; init; } = [];

    public TeamSlot Copy() => new()
    {
        Species = Species, Item = Item, Ability = Ability, Tera = Tera, Moves = [..Moves]
    };
}
