using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Dex;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Misc.Pokemon;

public class PokemonInfoAction : IBotAction
{
    private static readonly Dictionary<string, string> ABILITY_SLOTS = new()
    {
        ["H"] = "hidden",
        ["S"] = "special event"
    };

    private readonly IDexManager _dexManager;

    public PokemonInfoAction(IDexManager dexManager)
    {
        _dexManager = dexManager;
    }

    public string Name => "pokemon_info";

    public string Description =>
        "Look up a Pokémon in the Pokédex: types, base stats, abilities, evolutions, formes and type matchups. " +
        "Takes English or French names. Use it rather than answering from memory.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "pokemon": { "type": "string", "description": "The Pokémon, e.g. Garchomp, Ogerpon-Wellspring, Carchacrok" }
          },
          "required": ["pokemon"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var name = arguments.ReadString("pokemon");
        if (name.Length == 0)
        {
            return Task.FromResult("Missing the Pokémon's name.");
        }

        var species = FindSpecies(name.ToLowerAlphaNum());
        return Task.FromResult(species == null ? $"No Pokémon named {name} in the Pokédex." : Describe(species));
    }

    private PokedexEntry FindSpecies(string id)
    {
        if (_dexManager.Species.TryGetValue(id, out var species))
        {
            return species;
        }

        // Only the remote dex has French names
        var englishName = _dexManager.Pokedex?
            .FirstOrDefault(pokemon => pokemon.Name?.French?.ToLowerAlphaNum() == id)?
            .Name.English;
        return englishName != null ? _dexManager.Species.GetValueOrDefault(englishName.ToLowerAlphaNum()) : null;
    }

    private string Describe(PokedexEntry species)
    {
        var lines = new List<string> { $"{species.Name} (#{species.Num}), type {string.Join("/", species.Types ?? [])}" };
        if (species.BaseStats is { } stats)
        {
            var total = stats.Hp + stats.Atk + stats.Def + stats.Spa + stats.Spd + stats.Spe;
            lines.Add($"Base stats: {stats.Hp} HP, {stats.Atk} Atk, {stats.Def} Def, {stats.Spa} SpA, " +
                      $"{stats.Spd} SpD, {stats.Spe} Spe (total {total})");
        }

        if (species.Abilities is { Count: > 0 })
        {
            lines.Add("Abilities: " + string.Join(", ", species.Abilities.Select(ability =>
                ABILITY_SLOTS.TryGetValue(ability.Key, out var slot) ? $"{ability.Value} ({slot})" : ability.Value)));
        }

        if (!string.IsNullOrEmpty(species.Prevo))
        {
            lines.Add($"Evolves from {species.Prevo}");
        }

        if (species.Evos is { Length: > 0 })
        {
            lines.Add($"Evolves into {string.Join(", ", species.Evos)}");
        }

        if (species.OtherFormes is { Length: > 0 })
        {
            lines.Add($"Other formes: {string.Join(", ", species.OtherFormes)}");
        }

        // The remote dex only describes base formes: a forme can have other types
        var pokemon = string.IsNullOrEmpty(species.BaseSpecies)
            ? _dexManager.Pokedex?.FirstOrDefault(entry => entry.PokedexId == species.Num)
            : null;
        if (pokemon == null)
        {
            return string.Join(". ", lines) + ".";
        }

        if (!string.IsNullOrEmpty(pokemon.Name?.French))
        {
            lines.Add($"French name: {pokemon.Name.French}");
        }

        var resistances = pokemon.Resistances ?? [];
        AddMatchups(lines, "Weak to", resistances.Where(resistance => resistance.Multiplier > 1));
        AddMatchups(lines, "Resists", resistances.Where(resistance => resistance.Multiplier is > 0 and < 1));
        AddMatchups(lines, "Immune to", resistances.Where(resistance => resistance.Multiplier == 0));
        return string.Join(". ", lines) + ". (Type names in the matchups are French.)";
    }

    private static void AddMatchups(List<string> lines, string label, IEnumerable<Resistance> resistances)
    {
        var matchups = resistances.Select(resistance => $"{resistance.Name} x{resistance.Multiplier}").ToList();
        if (matchups.Count > 0)
        {
            lines.Add($"{label} {string.Join(", ", matchups)}");
        }
    }
}
