using System.Text.Json;
using ElsaMina.Commands.Misc.Pokemon;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Dex;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Misc.Pokemon;

public class TranslatePokemonNameActionTest
{
    private IContext _context;
    private TranslatePokemonNameAction _action;

    [SetUp]
    public void SetUp()
    {
        var dexManager = Substitute.For<IDexManager>();
        dexManager.Pokedex.Returns([
            new ElsaMina.Core.Services.Dex.Pokemon
            {
                PokedexId = 445, Name = new Name { English = "Garchomp", French = "Carchacrok", Japanese = "ガブリアス" }
            },
            new ElsaMina.Core.Services.Dex.Pokemon
            {
                PokedexId = 122, Name = new Name { English = "Mr. Mime", French = "M. Mime", Japanese = "バリヤード" }
            }
        ]);
        _context = Substitute.For<IContext>();
        _action = new TranslatePokemonNameAction(dexManager);
    }

    [Test]
    [TestCase("Carchacrok")]
    [TestCase("garchomp")]
    [TestCase("ガブリアス")]
    public async Task Test_ExecuteAsync_ShouldGiveTheNamesInEveryLanguage_FromTheNameInAnyOfThem(string name)
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Name(name));

        // Assert
        Assert.That(result, Is.EqualTo("#445: English Garchomp, French Carchacrok, Japanese ガブリアス"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldIgnorePunctuationAndSpaces()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Name("mr mime"));

        // Assert
        Assert.That(result, Is.EqualTo("#122: English Mr. Mime, French M. Mime, Japanese バリヤード"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenNoPokemonHasTheName()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Name("Agumon"));

        // Assert
        Assert.That(result, Is.EqualTo("No Pokémon named Agumon in the Pokédex."));
    }

    private static JsonElement Name(string name) => JsonElement.Parse($$"""{ "name": "{{name}}" }""");
}
