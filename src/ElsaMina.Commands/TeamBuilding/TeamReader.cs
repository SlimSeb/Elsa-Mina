using ElsaMina.Commands.TeamBuilding.Data;
using ElsaMina.Commands.Teams.TeamProviders;
using ElsaMina.Core.Services.Teams;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.TeamBuilding;

public sealed class TeamReader : ITeamReader
{
    private readonly ITeamLinkMatchFactory _teamLinkMatchFactory;
    private readonly ITeamBuilderResources _resources;

    public TeamReader(ITeamLinkMatchFactory teamLinkMatchFactory, ITeamBuilderResources resources)
    {
        _teamLinkMatchFactory = teamLinkMatchFactory;
        _resources = resources;
    }

    private TeamBuilderData Data => _resources.Data;

    public async Task<IReadOnlyList<TeamSlot>> ReadAsync(string text, CancellationToken cancellationToken = default)
    {
        var link = _teamLinkMatchFactory.FindTeamLinkMatch(text);
        var team = link == null
            ? text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(name => new TeamSlot { Species = ReadSpecies(name) }).ToList()
            : await ReadLinkAsync(link, cancellationToken);
        if (team.Count > TeamVocabulary.POKEMON_COUNT)
        {
            throw new TeamBuilderException("teambuilding_too_many_pokemon");
        }

        return team;
    }

    private async Task<List<TeamSlot>> ReadLinkAsync(ITeamLinkMatch link, CancellationToken cancellationToken)
    {
        var sharedTeam = await link.GetTeamExport(cancellationToken);
        if (string.IsNullOrWhiteSpace(sharedTeam?.TeamExport))
        {
            throw new TeamBuilderException("teambuilding_unreadable_link");
        }

        return ShowdownTeamsUtils.DeserializeTeamExport(sharedTeam.TeamExport).Select(ReadSet).ToList();
    }

    private TeamSlot ReadSet(PokemonSet set) => new()
    {
        Species = ReadSpecies(set.Species),
        Item = ReadId(set.Item),
        Ability = ReadId(set.Ability),
        Tera = ReadId(set.TeraType),
        Moves = (set.Moves ?? []).Select(move => move.ToLowerAlphaNum()).Where(move => move.Length > 0).Distinct()
            .Take(TeamVocabulary.MOVE_COUNT).ToList()
    };

    /// <summary>
    /// Formes that only look different count as their base species, as in the training data.
    /// </summary>
    private string ReadSpecies(string name)
    {
        var id = name.ToLowerAlphaNum();
        id = Data.Canonical.GetValueOrDefault(id, id);
        return Data.Species.ContainsKey(id) || Data.BannedSpecies.Contains(id)
            ? id
            : throw new TeamBuilderException("teambuilding_unknown_pokemon", name);
    }

    private static string ReadId(string name)
    {
        var id = name?.ToLowerAlphaNum();
        return string.IsNullOrEmpty(id) ? null : id;
    }
}
