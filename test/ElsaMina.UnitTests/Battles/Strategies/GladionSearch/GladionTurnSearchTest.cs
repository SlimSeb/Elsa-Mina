using System.Text.Json.Nodes;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Strategies.GladionObservationV2;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The search with a scripted simulator: Earthquake hits Eelektross's Levitate, Rock Blast takes it to 40%, and the
/// value is the opponent's active's missing HP. tools/gladion/tests/test_search.py checks the Python search the same way.
/// </summary>
public class GladionTurnSearchTest
{
    private const int EARTHQUAKE = 6;
    private const int ROCK_BLAST = 7;
    private const int FIRST_OPPONENT_SLOT = 6;
    private const int SLOTS = 12;
    private const int ACTIVE_FEATURE = 3;
    private const int HP_FEATURE = 5;
    private static readonly GladionModelOptions OPTIONS = new(BattleDecisionStrategy.GladionV1_22M,
        Path.Join(AppContext.BaseDirectory, "Models", "GladionV1_22M"));
    private static readonly string[] END_OF_TURN = ["|upkeep", "|turn|2"];
    private static readonly string[] NEXT_TURN = ["|upkeep", "|turn|9"];
    private const string MAGNEZONE_IN = "|switch|p2a: Magnezone|Magnezone, L85|100/100";

    private SearchTestBattle _battle;
    private IShowdownSimulator _simulator;
    private IGladionModel _model;
    private GladionEncoderV2 _encoder;
    private GladionTurnSearch _search;

    [SetUp]
    public void SetUp()
    {
        _battle = new SearchTestBattle();
        _simulator = Substitute.For<IShowdownSimulator>();
        _simulator.IsAvailable.Returns(true);
        _model = Substitute.For<IGladionModel>();
        _model.Evaluate(Arg.Any<BattleObservation>()).Returns(call =>
        {
            var observation = call.Arg<BattleObservation>();
            var size = observation.MonFeatureSize;
            var active = Enumerable.Range(FIRST_OPPONENT_SLOT, SLOTS - FIRST_OPPONENT_SLOT)
                .FirstOrDefault(slot => observation.MonFeatures[slot * size + ACTIVE_FEATURE] > 0, FIRST_OPPONENT_SLOT);
            return (new float[BattleObservation.ActionCount], -observation.MonFeatures[active * size + HP_FEATURE]);
        });
        _encoder = new GladionEncoderV2(OPTIONS, TestBattleDex.Instance);
        _search = new GladionTurnSearch(_simulator, _battle.Parser);
    }

    private static SimulationLeaf Leaf(params string[] lines) => new([..lines, ..END_OF_TURN], null);

    private void SimulatorReplies(SimulationLeaf earthquake, SimulationLeaf rockBlast)
    {
        // The third candidate's turns are refused (null): the search keeps the two others
        var reply = new SimulationReply(
        [
            new SimulationDeterminization(["coil"], [[[earthquake]], [[rockBlast]], [[null]]])
        ], null);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(reply);
    }

    /// <summary>
    /// A guessing game: Eelektross stays in and uses Thunderbolt, or Magnezone comes in. Earthquake only hurts Magnezone
    /// (to 10%, Eelektross has Levitate), Rock Blast hurts Eelektross (to 40%) more than Magnezone (to 90%). The
    /// equilibrium mixes: Eelektross stays 4 times in 7, we play Earthquake 5 times in 14, Rock Blast 9 times in 14.
    /// </summary>
    private void SimulatorRepliesWithAGuessingGame()
    {
        var reply = new SimulationReply(
        [
            new SimulationDeterminization(["thunderbolt", "Magnezone"],
            [
                [
                    [Turn("|move|p1a: Sandaconda|Earthquake|p2a: Eelektross",
                        "|-immune|p2a: Eelektross|[from] ability: Levitate")],
                    [Turn(MAGNEZONE_IN, "|move|p1a: Sandaconda|Earthquake|p2a: Magnezone",
                        "|-damage|p2a: Magnezone|10/100")]
                ],
                [
                    [Turn("|move|p1a: Sandaconda|Rock Blast|p2a: Eelektross", "|-damage|p2a: Eelektross|40/100")],
                    [Turn(MAGNEZONE_IN, "|move|p1a: Sandaconda|Rock Blast|p2a: Magnezone",
                        "|-damage|p2a: Magnezone|90/100")]
                ],
                [[null], [null]]
            ])
        ], null);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(reply);
    }

    private static SimulationLeaf Turn(params string[] lines) => new([..lines, ..NEXT_TURN], null);

    private void Play(params string[] lines)
    {
        foreach (var line in lines)
        {
            _battle.Apply(line);
        }
    }

    private Task<int?> ChooseAsync()
    {
        var observation = _encoder.Encode(_battle.Context);
        var logits = Enumerable.Repeat(-10f, BattleObservation.ActionCount).ToArray();
        logits[EARTHQUAKE] = 5f;
        logits[ROCK_BLAST] = 4f;
        return _search.ChooseAsync(_battle.Context, logits, observation.Mask, observation, _model, _encoder);
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldPlayTheCandidateWithTheBestSimulatedTurn()
    {
        // Arrange
        SimulatorReplies(
            Leaf("|move|p1a: Sandaconda|Earthquake|p2a: Eelektross",
                "|-immune|p2a: Eelektross|[from] ability: Levitate"),
            Leaf("|move|p1a: Sandaconda|Rock Blast|p2a: Eelektross", "|-damage|p2a: Eelektross|40/100"));

        // Act
        var action = await ChooseAsync();

        // Assert
        Assert.That(action, Is.EqualTo(ROCK_BLAST));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldAskForTheModelsLikelyActions()
    {
        // Arrange
        JsonObject sent = null;
        var reply = new SimulationReply([new SimulationDeterminization(["coil"], [[[Leaf()]], [[Leaf()]], [[Leaf()]]])],
            null);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            sent = call.Arg<JsonObject>();
            return reply;
        });

        // Act
        await ChooseAsync();

        // Assert: the three most likely actions
        var ours = sent["ours"].AsArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ours, Has.Count.EqualTo(3));
            Assert.That((string)ours[0]["move"], Is.EqualTo("earthquake"));
            Assert.That((string)ours[1]["move"], Is.EqualTo("rockblast"));
            Assert.That((bool)ours[1]["tera"], Is.False);
            Assert.That((string)sent["position"]["us"], Is.EqualTo("p1"));
        }
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldPreferAWin_WhenATurnEndsTheBattle()
    {
        // Arrange
        SimulatorReplies(new SimulationLeaf(["|win|Elsa"], "p1"),
            Leaf("|move|p1a: Sandaconda|Rock Blast|p2a: Eelektross", "|-damage|p2a: Eelektross|0 fnt"));

        // Act
        var action = await ChooseAsync();

        // Assert
        Assert.That(action, Is.EqualTo(EARTHQUAKE));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldPlayTheBestScoreAgainstTheEquilibrium_WhenNotPlayingTheMix()
    {
        // Arrange: against the opponent's equilibrium both candidates score the same, the model prefers Earthquake
        _search = new GladionTurnSearch(_simulator, _battle.Parser, new GladionSearchOptions { PlayMix = false });
        SimulatorRepliesWithAGuessingGame();

        // Act
        var action = await ChooseAsync();

        // Assert
        Assert.That(action, Is.EqualTo(EARTHQUAKE));
    }

    [Test]
    [TestCase(0.2, EARTHQUAKE)]
    [TestCase(0.5, ROCK_BLAST)]
    [TestCase(0.9, ROCK_BLAST)]
    public async Task Test_ChooseAsync_ShouldDrawFromOurEquilibriumMix_WhenTheOpponentHasNoHistoryInTheMatchup(
        double draw, int expected)
    {
        // Arrange: Earthquake weighs 5/14 in our mix
        _search = new GladionTurnSearch(_simulator, _battle.Parser,
            new GladionSearchOptions { Random = new FixedRandom(draw) });
        SimulatorRepliesWithAGuessingGame();

        // Act
        var action = await ChooseAsync();

        // Assert
        Assert.That(action, Is.EqualTo(expected));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldExpectTheOpponentToStay_WhenItStayedInBeforeInTheSameMatchup()
    {
        // Arrange: a draw that would play Earthquake from the mix
        _search = new GladionTurnSearch(_simulator, _battle.Parser,
            new GladionSearchOptions { Random = new FixedRandom(0.2) });
        Play("|move|p2a: Eelektross|Thunderbolt|p1a: Sandaconda", "|-immune|p1a: Sandaconda", "|upkeep", "|turn|2");
        SimulatorRepliesWithAGuessingGame();

        // Act
        var action = await ChooseAsync();

        // Assert
        Assert.That(action, Is.EqualTo(ROCK_BLAST));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldExpectTheSwitch_WhenTheOpponentSwitchedBeforeInTheSameMatchup()
    {
        // Arrange: a draw that would play Rock Blast from the mix; Magnezone came in on turn 1, Eelektross back on 2
        _search = new GladionTurnSearch(_simulator, _battle.Parser,
            new GladionSearchOptions { Random = new FixedRandom(0.9) });
        Play(MAGNEZONE_IN, "|move|p1a: Sandaconda|Rock Blast|p2a: Magnezone", "|-damage|p2a: Magnezone|90/100",
            "|upkeep", "|turn|2", "|switch|p2a: Eelektross|Eelektross, L87, F|100/100", "|upkeep", "|turn|3");
        SimulatorRepliesWithAGuessingGame();

        // Act
        var action = await ChooseAsync();

        // Assert
        Assert.That(action, Is.EqualTo(EARTHQUAKE));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldNotSearch_WhenTheSimulatorIsMissing()
    {
        // Arrange
        _simulator.IsAvailable.Returns(false);

        // Act
        var action = await ChooseAsync();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(action, Is.Null);
            await _simulator.DidNotReceive().SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>());
        }
    }
}
