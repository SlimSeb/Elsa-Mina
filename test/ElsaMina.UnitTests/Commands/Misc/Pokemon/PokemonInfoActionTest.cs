using System.Text.Json;
using ElsaMina.Commands.Misc.Pokemon;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Dex;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Misc.Pokemon;

public class PokemonInfoActionTest
{
    private IDexManager _dexManager;
    private IContext _context;
    private PokemonInfoAction _action;

    [SetUp]
    public void SetUp()
    {
        _dexManager = Substitute.For<IDexManager>();
        _dexManager.Species.Returns(new Dictionary<string, PokedexEntry>
        {
            ["garchomp"] = new()
            {
                Num = 445, Name = "Garchomp", Types = ["Dragon", "Ground"],
                BaseStats = new BaseStats { Hp = 108, Atk = 130, Def = 95, Spa = 80, Spd = 85, Spe = 102 },
                Abilities = new Dictionary<string, string> { ["0"] = "Sand Veil", ["H"] = "Rough Skin" },
                Prevo = "Gabite", OtherFormes = ["Garchomp-Mega"]
            },
            ["garchompmega"] = new()
            {
                Num = 445, Name = "Garchomp-Mega", Types = ["Dragon", "Ground"], BaseSpecies = "Garchomp",
                Forme = "Mega"
            }
        });
        _dexManager.Pokedex.Returns([
            new ElsaMina.Core.Services.Dex.Pokemon
            {
                PokedexId = 445,
                Name = new Name { English = "Garchomp", French = "Carchacrok" },
                Resistances =
                [
                    new Resistance { Name = "Glace", Multiplier = 4 },
                    new Resistance { Name = "Feu", Multiplier = 0.5 },
                    new Resistance { Name = "Électrik", Multiplier = 0 }
                ]
            }
        ]);
        _context = Substitute.For<IContext>();
        _action = new PokemonInfoAction(_dexManager);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldDescribeThePokemon()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("Garchomp"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Garchomp (#445), type Dragon/Ground"));
            Assert.That(result, Does.Contain("108 HP, 130 Atk, 95 Def, 80 SpA, 85 SpD, 102 Spe (total 600)"));
            Assert.That(result, Does.Contain("Abilities: Sand Veil, Rough Skin (hidden)"));
            Assert.That(result, Does.Contain("Evolves from Gabite"));
            Assert.That(result, Does.Contain("Other formes: Garchomp-Mega"));
            Assert.That(result, Does.Contain("French name: Carchacrok"));
            Assert.That(result, Does.Contain("Weak to Glace x4"));
            Assert.That(result, Does.Contain("Resists Feu x0.5"));
            Assert.That(result, Does.Contain("Immune to Électrik x0"));
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldFindThePokemon_ByItsFrenchName()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("Carchacrok"));

        // Assert
        Assert.That(result, Does.StartWith("Garchomp (#445)"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldLeaveOutTheMatchups_ForAForme()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("Garchomp-Mega"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Garchomp-Mega (#445)"));
            Assert.That(result, Does.Not.Contain("Weak to"));
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenThePokemonIsUnknown()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("Missingno"));

        // Assert
        Assert.That(result, Is.EqualTo("No Pokémon named Missingno in the Pokédex."));
    }

    private static JsonElement Arguments(string pokemon)
    {
        return JsonElement.Parse($$"""{ "pokemon": "{{pokemon}}" }""");
    }
}
