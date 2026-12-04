using System.Diagnostics;
using System.Text.Json.Nodes;
using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Strategies.GladionObservationV2;
using ElsaMina.Battles.Strategies.GladionSearch;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// gladion-mcts on the states search_sim.js exports, both real (built in tools/gladion/mcts, the Showdown checkout in
/// tools/gladion/pokemon-showdown, when they are on this machine): the request ElsaMina writes is the one the engine
/// reads.
/// </summary>
public class MctsEngineTest
{
    private static readonly JsonObject[] CANDIDATES =
    [
        new() { ["kind"] = "move", ["move"] = "earthquake", ["tera"] = false },
        new() { ["kind"] = "switch", ["name"] = "Clodsire" }
    ];

    private ShowdownSimulator _simulator;
    private MctsEngine _engine;

    [SetUp]
    public void SetUp()
    {
        var configuration = Substitute.For<IBattlesConfiguration>();
        configuration.ShowdownDirectory.Returns(GladionToolsPaths.Showdown);
        configuration.NodePath.Returns("");
        configuration.MctsEnginePath.Returns(GladionToolsPaths.MctsEngine);
        _simulator = new ShowdownSimulator(configuration);
        _engine = new MctsEngine(configuration);
        Assume.That(_simulator.IsAvailable && _engine.IsAvailable,
            "needs Node, tools/gladion/pokemon-showdown and gladion-mcts (cargo build --release in tools/gladion/mcts)");
    }

    [TearDown]
    public void TearDown()
    {
        _simulator.Dispose();
        _engine.Dispose();
    }

    [Test]
    public async Task Test_SearchAsync_ShouldSearchEachExportedState()
    {
        // Arrange
        var battle = new SearchTestBattle();
        var simulated = await _simulator.SimulateAsync(new JsonObject
        {
            ["position"] = SearchPositionBuilder.Build(battle.Context),
            ["ours"] = new JsonArray(CANDIDATES.Select(candidate => candidate.DeepClone()).ToArray()),
            ["determinizations"] = 1,
            ["samples"] = 1,
            ["seed"] = 7,
            ["export"] = 2
        });
        var request = new JsonObject
        {
            ["states"] = new JsonArray(simulated.States.Select(state => state.DeepClone()).ToArray()),
            ["ours"] = new JsonArray(CANDIDATES.Select(candidate => candidate.DeepClone()).ToArray()),
            ["iterations"] = 2000,
            ["seed"] = 3,
            ["threads"] = 1,
            ["tera_penalty"] = 0.0
        };

        // Act
        var reply = await _engine.SearchAsync(request, TimeSpan.FromSeconds(10));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(simulated.States, Has.Count.EqualTo(2));
            Assert.That(reply.Results, Has.Count.EqualTo(2));
            Assert.That(reply.Results.Select(result => result.Error), Has.All.Null);
            Assert.That(reply.Results.Select(result => result.Iterations), Has.All.EqualTo(2000));
            Assert.That(reply.Results.SelectMany(result => result.Candidates).Select(row => row.Visits),
                Has.All.Positive);
            Assert.That(reply.Results.SelectMany(result => result.Opponent).Select(row => row.Label),
                Has.None.StartsWith("Unrevealed"));
        }
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldSearchDeepWithTheRealModel()
    {
        // Arrange: GladionV1_1_22M itself, end to end (position, simulator, replays, ONNX values, engine)
        var options = new GladionModelOptions(BattleDecisionStrategy.GladionV1_1_22M,
            Path.Join(AppContext.BaseDirectory, "Models", "GladionV1_1_22M"));
        using var model = new GladionOnnxModel(options);
        var encoder = new GladionEncoderV2(options, TestBattleDex.Instance);
        var battle = new SearchTestBattle();
        var search = new GladionTurnSearch(_simulator, battle.Parser, _engine);
        var observation = encoder.Encode(battle.Context);
        var (logits, _) = model.Evaluate(observation);
        var stopwatch = Stopwatch.StartNew();

        // Act
        var action = await search.ChooseDeepAsync(battle.Context, logits, observation.Mask, observation, model,
            encoder);

        // Assert: a legal action, within the time a ladder turn allows
        using (Assert.EnterMultipleScope())
        {
            Assert.That(action, Is.Not.Null);
            Assert.That(observation.Mask[action.Value], Is.True);
            Assert.That(stopwatch.Elapsed, Is.LessThan(search.Timeout));
        }

        await TestContext.Out.WriteLineAsync($"searched deep in {stopwatch.ElapsedMilliseconds} ms: action {action}");
    }
}
