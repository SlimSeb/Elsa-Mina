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
/// The deep search's engine is scripted too: its results rank the candidates (Earthquake, Rock Blast, a third).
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
    private static readonly int[] MODEL_CANDIDATES = [EARTHQUAKE, ROCK_BLAST];
    // EngineScores(BETTER, WORSE): mean scores 0.7 and 0.4 on [-1, 1], 500 of the 1,000 visits each
    private static readonly double[] BETTER_WORSE_DEEP_SCORES = [0.4, -0.2];
    private static readonly double[] EVEN_VISIT_SHARES = [0.5, 0.5, 0.0];
    private const string MAGNEZONE_IN = "|switch|p2a: Magnezone|Magnezone, L85|100/100";
    private const double TIED = 0.6;
    private const double JUST_TIED = 0.605;
    private const double WORSE = 0.4;
    private const double BETTER = 0.7;

    private SearchTestBattle _battle;
    private IShowdownSimulator _simulator;
    private IMctsEngine _engine;
    private IGladionModel _model;
    private GladionEncoderV2 _encoder;
    private GladionTurnSearch _search;

    [SetUp]
    public void SetUp()
    {
        _battle = new SearchTestBattle();
        _simulator = Substitute.For<IShowdownSimulator>();
        _simulator.IsAvailable.Returns(true);
        _engine = Substitute.For<IMctsEngine>();
        _engine.IsAvailable.Returns(true);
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

    private SimulationReply SimulatorReplies(SimulationLeaf earthquake, SimulationLeaf rockBlast)
    {
        // The third candidate's turns are refused (null): the search keeps the two others
        var reply = new SimulationReply(
        [
            new SimulationDeterminization(["coil"], [[[earthquake]], [[rockBlast]], [[null]]])
        ], null, [State()]);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(reply);
        return reply;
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
        ], null, [State()]);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(reply);
    }

    private static SimulationLeaf Turn(params string[] lines) => new([..lines, ..NEXT_TURN], null);

    /// <summary>
    /// The part of search_sim.js's exported state the tests look at (the engine is scripted).
    /// </summary>
    private static JsonObject State() => new() { ["us"] = "p1" };

    /// <summary>
    /// The deep search with the scripted engine (the one-turn search's settings otherwise the defaults).
    /// </summary>
    private GladionTurnSearch DeepSearch(GladionSearchOptions options = null) =>
        new(_simulator, _battle.Parser, _engine, options ?? new GladionSearchOptions());

    /// <summary>
    /// The engine's reply: per state searched, Earthquake's and Rock Blast's mean scores (the third candidate never
    /// played there).
    /// </summary>
    private MctsReply EngineScores(double earthquake, double rockBlast)
    {
        var rows = new List<MctsOptionResult>
        {
            new(null, 500, earthquake), new(null, 500, rockBlast), null
        };
        var reply = new MctsReply([new MctsStateResult(1000, 500, rows, [], null)], null);
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(reply);
        return reply;
    }

    private void Play(params string[] lines)
    {
        foreach (var line in lines)
        {
            _battle.Apply(line);
        }
    }

    /// <summary>
    /// The model's logits: Earthquake, then Rock Blast, then the rest.
    /// </summary>
    private static float[] Logits()
    {
        var logits = Enumerable.Repeat(-10f, BattleObservation.ActionCount).ToArray();
        logits[EARTHQUAKE] = 5f;
        logits[ROCK_BLAST] = 4f;
        return logits;
    }

    private Task<int?> ChooseAsync()
    {
        var observation = _encoder.Encode(_battle.Context);
        return _search.ChooseAsync(_battle.Context, Logits(), observation.Mask, observation, _model, _encoder);
    }

    private Task<int?> ChooseDeepAsync(GladionTurnSearch search)
    {
        var observation = _encoder.Encode(_battle.Context);
        return search.ChooseDeepAsync(_battle.Context, Logits(), observation.Mask, observation, _model, _encoder);
    }

    private Task<TurnSearchReport> SearchAsync(GladionTurnSearch search, bool deep)
    {
        var observation = _encoder.Encode(_battle.Context);
        return search.SearchAsync(_battle.Context, Logits(), observation.Mask, observation, (_model, _encoder), deep);
    }

    /// <summary>
    /// The one-turn search's choice in <see cref="SimulatorReplies"/>' scenario: Rock Blast.
    /// </summary>
    private SimulationReply SimulatorPrefersRockBlast() =>
        SimulatorReplies(
            Leaf("|move|p1a: Sandaconda|Earthquake|p2a: Eelektross",
                "|-immune|p2a: Eelektross|[from] ability: Levitate"),
            Leaf("|move|p1a: Sandaconda|Rock Blast|p2a: Eelektross", "|-damage|p2a: Eelektross|40/100"));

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

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldPlayWhatMctsFindsBest_WhenItDisagreesWithTheOneTurnSearch()
    {
        // Arrange
        SimulatorPrefersRockBlast();
        EngineScores(BETTER, WORSE);

        // Act
        var action = await ChooseDeepAsync(DeepSearch());

        // Assert
        Assert.That(action, Is.EqualTo(EARTHQUAKE));
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldSendTheExportedStatesAndTheCandidatesToTheEngine()
    {
        // Arrange
        JsonObject simulated = null;
        JsonObject searched = null;
        var reply = SimulatorPrefersRockBlast();
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            simulated = call.Arg<JsonObject>();
            return reply;
        });
        var engineReply = EngineScores(BETTER, WORSE);
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            searched = call.Arg<JsonObject>();
            return engineReply;
        });

        // Act
        await ChooseDeepAsync(DeepSearch());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That((int)simulated["export"], Is.EqualTo(4));
            Assert.That(searched["states"].AsArray(), Has.Count.EqualTo(1));
            Assert.That((string)searched["states"][0]["us"], Is.EqualTo("p1"));
            Assert.That(searched["ours"].ToJsonString(), Is.EqualTo(simulated["ours"].ToJsonString()));
            Assert.That((int)searched["ms"], Is.EqualTo(new GladionSearchOptions().MctsMilliseconds));
            Assert.That((int)searched["threads"], Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldLetTheOneTurnScoreBreakATie()
    {
        // Arrange: Earthquake's deep score is a hair better, within the tie margin
        SimulatorPrefersRockBlast();
        EngineScores(JUST_TIED, TIED);

        // Act
        var action = await ChooseDeepAsync(DeepSearch(new GladionSearchOptions { PlayMix = false }));

        // Assert
        Assert.That(action, Is.EqualTo(ROCK_BLAST));
    }

    [Test]
    [TestCase(0.2, EARTHQUAKE)]
    [TestCase(0.5, ROCK_BLAST)]
    public async Task Test_ChooseDeepAsync_ShouldDrawFromTheOneTurnMix_WhenMctsTiesTheCandidates(double draw,
        int expected)
    {
        // Arrange: the guessing game, where Earthquake weighs 5/14 in the one-turn mix
        SimulatorRepliesWithAGuessingGame();
        EngineScores(TIED, TIED);

        // Act
        var action = await ChooseDeepAsync(DeepSearch(new GladionSearchOptions { Random = new FixedRandom(draw) }));

        // Assert
        Assert.That(action, Is.EqualTo(expected));
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldPlayMctsClearBest_WhenTheOneTurnMixWouldDrawAnother()
    {
        // Arrange: a draw that would play Earthquake from the one-turn mix
        SimulatorRepliesWithAGuessingGame();
        EngineScores(WORSE, BETTER);

        // Act
        var action = await ChooseDeepAsync(DeepSearch(new GladionSearchOptions { Random = new FixedRandom(0.2) }));

        // Assert
        Assert.That(action, Is.EqualTo(ROCK_BLAST));
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldPlayTheOneTurnChoice_WhenTheEngineFails()
    {
        // Arrange
        SimulatorPrefersRockBlast();
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MctsReply>(new InvalidOperationException("gladion-mcts engine error")));

        // Act
        var action = await ChooseDeepAsync(DeepSearch());

        // Assert
        Assert.That(action, Is.EqualTo(ROCK_BLAST));
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldPlayTheOneTurnChoice_WhenNoStateCouldBeSearched()
    {
        // Arrange
        SimulatorPrefersRockBlast();
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new MctsReply([new MctsStateResult(0, 0, null, null, "unknown item: scopelens")], null));

        // Act
        var action = await ChooseDeepAsync(DeepSearch());

        // Assert
        Assert.That(action, Is.EqualTo(ROCK_BLAST));
    }

    [Test]
    public async Task Test_ChooseDeepAsync_ShouldSearchOneTurnAlone_WhenTheEngineIsMissing()
    {
        // Arrange
        _engine.IsAvailable.Returns(false);
        JsonObject simulated = null;
        var reply = SimulatorPrefersRockBlast();
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            simulated = call.Arg<JsonObject>();
            return reply;
        });
        var search = DeepSearch();

        // Act
        var action = await ChooseDeepAsync(search);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(action, Is.EqualTo(ROCK_BLAST));
            Assert.That(search.IsDeepAvailable, Is.False);
            Assert.That(simulated.ContainsKey("export"), Is.False);
            await _engine.DidNotReceive()
                .SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_SearchAsync_ShouldReportOurEquilibriumMix_WhenNotPlayingTheMix()
    {
        // Arrange: Earthquake weighs 5/14 in our mix, Rock Blast 9/14; the third candidate has no valid turn
        _search = new GladionTurnSearch(_simulator, _battle.Parser, new GladionSearchOptions { PlayMix = false });
        SimulatorRepliesWithAGuessingGame();

        // Act
        var report = await SearchAsync(_search, false);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Candidates.Take(2), Is.EqualTo(MODEL_CANDIDATES));
            Assert.That(report.OneTurn.Mix[0], Is.EqualTo(5.0 / 14).Within(0.02));
            Assert.That(report.OneTurn.Mix[1], Is.EqualTo(9.0 / 14).Within(0.02));
            Assert.That(report.OneTurn.Mix[2], Is.Zero);
            Assert.That(double.IsNaN(report.OneTurn.Scores[2]), Is.True);
            Assert.That(report.Deep, Is.Null);
            Assert.That(report.Choice, Is.EqualTo(EARTHQUAKE));
        }
    }

    [Test]
    public async Task Test_SearchAsync_ShouldReportTheDeepScoresAndVisitShares()
    {
        // Arrange: 500 visits each for Earthquake (mean 0.7) and Rock Blast (mean 0.4), none for the third
        SimulatorPrefersRockBlast();
        EngineScores(BETTER, WORSE);

        // Act
        var report = await SearchAsync(DeepSearch(), true);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Deep.Scores.Take(2), Is.EqualTo(BETTER_WORSE_DEEP_SCORES).Within(1e-9));
            Assert.That(report.Deep.Shares, Is.EqualTo(EVEN_VISIT_SHARES).Within(1e-9));
            Assert.That(report.Deep.Searched, Is.EqualTo(1));
            Assert.That(report.Deep.Failure, Is.Null);
            Assert.That(report.Choice, Is.EqualTo(EARTHQUAKE));
            Assert.That(CandidatePicker.Best(report.OneTurn.Scores), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Test_SearchAsync_ShouldSayWhyTheDeepSearchFellBack_WhenTheEngineFails()
    {
        // Arrange
        SimulatorPrefersRockBlast();
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<MctsReply>(new InvalidOperationException("gladion-mcts engine error")));

        // Act
        var report = await SearchAsync(DeepSearch(), true);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(report.Deep.Choice, Is.Null);
            Assert.That(report.Deep.Failure, Is.EqualTo("gladion-mcts engine error"));
            Assert.That(report.Choice, Is.EqualTo(ROCK_BLAST));
        }
    }
}
