using System.Diagnostics;
using System.Text.Json.Nodes;
using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Strategies.GladionObservationV2;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// search_sim.js on a real pokemon-showdown checkout (the one tools/gladion trains with, in tools/gladion/pokemon-showdown,
/// when it is on this machine): the position ElsaMina builds is the one the script reads.
/// </summary>
public class ShowdownSimulatorTest
{
    private static readonly string SHOWDOWN = GladionToolsPaths.Showdown;

    private ShowdownSimulator _simulator;

    [SetUp]
    public void SetUp()
    {
        var configuration = Substitute.For<IBattlesConfiguration>();
        configuration.ShowdownDirectory.Returns(SHOWDOWN);
        configuration.NodePath.Returns("");
        _simulator = new ShowdownSimulator(configuration);
        Assume.That(_simulator.IsAvailable, "needs Node and a pokemon-showdown checkout in tools/gladion/pokemon-showdown");
    }

    [TearDown]
    public void TearDown()
    {
        _simulator.Dispose();
    }

    [Test]
    public async Task Test_SimulateAsync_ShouldPlayOurCandidatesFromTheBuiltPosition()
    {
        // Arrange
        var battle = new SearchTestBattle();
        var request = new JsonObject
        {
            ["position"] = SearchPositionBuilder.Build(battle.Context),
            ["ours"] = new JsonArray(
                new JsonObject { ["kind"] = "move", ["move"] = "earthquake", ["tera"] = false },
                new JsonObject { ["kind"] = "switch", ["name"] = "Clodsire" }),
            ["determinizations"] = 2,
            ["samples"] = 1,
            ["seed"] = 7
        };

        // Act
        var reply = await _simulator.SimulateAsync(request);

        // Assert
        var guess = reply.Determinizations[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(reply.Determinizations, Has.Count.EqualTo(2));
            Assert.That(guess.Theirs, Is.Not.Empty);
            Assert.That(guess.Leaves[0][0][0].Lines,
                Does.Contain("|-immune|p2a: Eelektross|[from] ability: Levitate"));
            Assert.That(guess.Leaves[1][0][0].Lines, Has.Some.StartsWith("|switch|p1a: Clodsire"));
        }
    }

    [Test]
    public async Task Test_SimulateAsync_ShouldHealAtTheEndOfTheTurn_WhenOurWishIsPending()
    {
        // Arrange: Sandaconda (200/258) wished last turn
        var battle = new SearchTestBattle();
        battle.Apply("|move|p1a: Sandaconda|Wish|p1a: Sandaconda");
        battle.Apply("|upkeep");
        battle.Apply("|turn|2");
        var withWish = WishRequest(SearchPositionBuilder.Build(battle.Context));
        var withoutWish = WishRequest(SearchPositionBuilder.Build(new SearchTestBattle().Context));

        // Act
        var wished = await _simulator.SimulateAsync(withWish);
        var notWished = await _simulator.SimulateAsync(withoutWish);

        // Assert: the engine gets it too, half of Sandaconda's 258 HP at the end of this turn
        using (Assert.EnterMultipleScope())
        {
            Assert.That(WishHeals(wished), Is.Not.Empty);
            Assert.That(WishHeals(notWished), Is.Empty);
            Assert.That((int)wished.States[0]["sides"]["p1"]["wish"]["turns"], Is.EqualTo(1));
            Assert.That((int)wished.States[0]["sides"]["p1"]["wish"]["hp"], Is.EqualTo(129));
            Assert.That(notWished.States[0]["sides"]["p1"]["wish"], Is.Null);
        }
    }

    private static JsonObject WishRequest(JsonObject position) => new()
    {
        ["position"] = position,
        ["ours"] = new JsonArray(new JsonObject { ["kind"] = "move", ["move"] = "coil", ["tera"] = false }),
        ["determinizations"] = 1,
        ["samples"] = 1,
        ["seed"] = 7,
        ["export"] = 1
    };

    private static List<string> WishHeals(SimulationReply reply) =>
        reply.Determinizations[0].Leaves[0]
            .SelectMany(samples => samples)
            .Where(leaf => leaf != null)
            .SelectMany(leaf => leaf.Lines)
            .Where(line => line.StartsWith("|-heal|p1a: Sandaconda|", StringComparison.Ordinal) &&
                           line.EndsWith("|[from] move: Wish|[wisher] Sandaconda", StringComparison.Ordinal))
            .ToList();

    [Test]
    public async Task Test_ChooseAsync_ShouldSearchWithTheRealModel()
    {
        // Arrange: GladionV1_22M itself, end to end (position, simulator, replays, ONNX values)
        var options = new GladionModelOptions(BattleDecisionStrategy.GladionV1_22M,
            Path.Join(AppContext.BaseDirectory, "Models", "GladionV1_22M"));
        using var model = new GladionOnnxModel(options);
        var encoder = new GladionEncoderV2(options, TestBattleDex.Instance);
        var battle = new SearchTestBattle();
        var search = new GladionTurnSearch(_simulator, battle.Parser);
        var observation = encoder.Encode(battle.Context);
        var (logits, _) = model.Evaluate(observation);
        var stopwatch = Stopwatch.StartNew();

        // Act
        var action = await search.ChooseAsync(battle.Context, logits, observation.Mask, observation, model, encoder);

        // Assert: a legal action, within the time a ladder turn allows
        using (Assert.EnterMultipleScope())
        {
            Assert.That(action, Is.Not.Null);
            Assert.That(observation.Mask[action.Value], Is.True);
            Assert.That(stopwatch.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)));
        }

        await TestContext.Out.WriteLineAsync($"searched in {stopwatch.ElapsedMilliseconds} ms: action {action}");
    }
}
