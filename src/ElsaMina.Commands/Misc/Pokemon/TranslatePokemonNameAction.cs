using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Dex;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Misc.Pokemon;

/// <summary>
/// A Pokémon's name in English, French and Japanese, as the ptranslate command gives it.
/// </summary>
public class TranslatePokemonNameAction : IBotAction
{
    private readonly IDexManager _dexManager;

    public TranslatePokemonNameAction(IDexManager dexManager)
    {
        _dexManager = dexManager;
    }

    public string Name => "translate_pokemon_name";

    public string Description =>
        "Give a Pokémon's official name in English, French and Japanese, from its name in any of them. Use it " +
        "rather than translating names from memory.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "name": { "type": "string", "description": "The Pokémon's name in English, French or Japanese, e.g. Garchomp, Carchacrok, ガブリアス" }
          },
          "required": ["name"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var name = arguments.ReadString("name");
        if (name.Length == 0)
        {
            return Task.FromResult("Missing the Pokémon's name.");
        }

        var pokemon = _dexManager.Pokedex?.FirstOrDefault(entry => IsNamed(entry.Name, name));
        return Task.FromResult(pokemon == null
            ? $"No Pokémon named {name} in the Pokédex."
            : $"#{pokemon.PokedexId}: English {pokemon.Name.English}, French {pokemon.Name.French}, " +
              $"Japanese {pokemon.Name.Japanese}");
    }

    private static bool IsNamed(Name names, string name)
    {
        if (names == null)
        {
            return false;
        }

        // Japanese names have no letters ToLowerAlphaNum keeps: they are compared as written
        var id = name.ToLowerAlphaNum();
        return new[] { names.English, names.French, names.Japanese }
            .Where(candidate => !string.IsNullOrEmpty(candidate))
            .Any(candidate => string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase)
                              || (id.Length > 0 && candidate.ToLowerAlphaNum() == id));
    }
}
