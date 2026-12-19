using System.Text.Json;
using System.Text.Json.Nodes;
using ElsaMina.Commands.Ai.Calc;
using ElsaMina.Core.Contexts;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Commands.Ai.Calc;

public class DamageCalcActionTest
{
    private static readonly string[] REQUIRED_ARGUMENTS = ["attacker", "defender", "move"];

    private IDamageCalculator _damageCalculator;
    private IContext _context;
    private DamageCalcAction _action;

    [SetUp]
    public void SetUp()
    {
        _damageCalculator = Substitute.For<IDamageCalculator>();
        _context = Substitute.For<IContext>();
        _action = new DamageCalcAction(_damageCalculator);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRunTheCalculation_WithTheArgumentsTheModelFilled()
    {
        // Arrange
        CalcRequestDto sentRequest = null;
        _damageCalculator.Calculate(Arg.Do<CalcRequestDto>(request => sentRequest = request))
            .Returns("252+ Atk Garchomp Earthquake vs. 0 HP / 0 Def Heatran: 400-472 (103 - 122%) -- guaranteed OHKO");

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""
            {
              "attacker": { "name": "Garchomp", "nature": "Adamant", "evs": { "atk": 252 } },
              "defender": { "name": "Heatran" },
              "move": "Earthquake",
              "field": { "weather": "Sand" }
            }
            """));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.EndWith("guaranteed OHKO"));
            Assert.That(sentRequest.Attacker.Name, Is.EqualTo("Garchomp"));
            Assert.That(sentRequest.Attacker.Evs.Atk, Is.EqualTo(252));
            Assert.That(sentRequest.Defender.Name, Is.EqualTo("Heatran"));
            Assert.That(sentRequest.Move, Is.EqualTo("Earthquake"));
            Assert.That(sentRequest.Field.Weather, Is.EqualTo("Sand"));
            Assert.That(sentRequest.Gen, Is.EqualTo(9));
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldAskForTheMissingParts_WhenTheMoveIsMissing()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "attacker": { "name": "Garchomp" }, "defender": { "name": "Heatran" } }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Missing the attacker, the defender or the move."));
            _damageCalculator.DidNotReceiveWithAnyArgs().Calculate(default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldReportTheError_WhenTheCalculatorRejectsAName()
    {
        // Arrange
        _damageCalculator.Calculate(Arg.Any<CalcRequestDto>()).Throws(new ArgumentException("Unknown move Eartquake"));

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "attacker": { "name": "Garchomp" }, "defender": { "name": "Heatran" }, "move": "Eartquake" }"""));

        // Assert
        Assert.That(result, Does.StartWith("The calculation failed (Unknown move Eartquake)"));
    }

    [Test]
    public void Test_ParametersJsonSchema_ShouldDescribeThePokemonAndTheField()
    {
        // Act
        var schema = JsonNode.Parse(_action.ParametersJsonSchema);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(schema["properties"]["attacker"]["properties"]["evs"]["properties"]["spe"], Is.Not.Null);
            Assert.That(schema["properties"]["field"]["properties"]["defenderSide"]["properties"]["spikes"],
                Is.Not.Null);
            Assert.That(schema["required"].AsArray().Select(node => node.GetValue<string>()),
                Is.EqualTo(REQUIRED_ARGUMENTS));
        }
    }
}
