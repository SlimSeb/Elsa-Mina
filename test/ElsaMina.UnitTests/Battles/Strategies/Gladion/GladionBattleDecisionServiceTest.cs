using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Strategies.Prediction;
using ElsaMina.Battles.Strategies.Search;
using ElsaMina.Core.Services.Probabilities;
using System.Text.Json.Nodes;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Telemetry;
using ElsaMina.UnitTests.Battles.Strategies.GladionSearch;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Battles.Strategies.Gladion;

[TestFixture]
public class GladionBattleDecisionServiceTest
{
    // The calc fallback picks a random move: make it pick a move index the model never maps to
    private const int FALLBACK_MOVE_CHOICE = 99;
    private const int ACTION_COUNT = BattleObservation.ActionCount;
    private static readonly GladionModelOptions OPTIONS = new(BattleDecisionStrategy.GladionV1_22M, "Models/GladionV1_22M");
    private static readonly int[] SECOND_CHOICE = [2];
    private static readonly int[] THIRD_CHOICE = [3];
    private static readonly string[] GUARDED_MOVES = ["earthquake", "rockblast", "glare", "coil"];
    private static readonly int[] FOURTH_CHOICE = [4];
    private static readonly int[] FIFTH_CHOICE = [5];

    private IGladionModel _model;
    private IGladionEncoder _encoder;
    private IRandomService _randomService;
    private IShowdownSimulator _simulator;
    private GladionBattleDecisionService _service;
    private GladionBattleDecisionService _searchService;
    private IMctsEngine _engine;
    private IBattleTelemetryService _telemetryService;
    private GladionBattleDecisionService _deepSearchService;

    [SetUp]
    public void SetUp()
    {
        _model = Substitute.For<IGladionModel>();
        _model.IsLoaded.Returns(true);
        _encoder = Substitute.For<IGladionEncoder>();
        _randomService = Substitute.For<IRandomService>();
        _randomService.RandomElement(Arg.Any<IEnumerable<int>>()).Returns(FALLBACK_MOVE_CHOICE);
        var fallback = new CalcBasedBattleDecisionService(_randomService, Substitute.For<IOpponentMovesPredictor>(),
            Substitute.For<IBattleSearchAlgorithm>());
        _simulator = Substitute.For<IShowdownSimulator>();
        _telemetryService = Substitute.For<IBattleTelemetryService>();
        var guard = new GladionActionGuard(TestBattleDex.Instance);
        var search = new GladionTurnSearch(_simulator, new BattleMessageParser(TestBattleDex.Instance));
        _service = new GladionBattleDecisionService(_model, _encoder, fallback, guard, search, _telemetryService,
            OPTIONS);
        _searchService = new GladionBattleDecisionService(_model, _encoder, fallback, guard, search, _telemetryService,
            OPTIONS with { Strategy = BattleDecisionStrategy.GladionV1_22M_Search, Search = true });
        _engine = Substitute.For<IMctsEngine>();
        var deepSearch = new GladionTurnSearch(_simulator, new BattleMessageParser(TestBattleDex.Instance), _engine);
        _deepSearchService = new GladionBattleDecisionService(_model, _encoder, fallback, guard, deepSearch,
            _telemetryService,
            OPTIONS with
            {
                Strategy = BattleDecisionStrategy.GladionV1_22M_DeepSearch, Search = true, DeepSearch = true
            });
    }

    private static BattleContext CreateSinglesContext(int activeSlots = 1)
    {
        var moves = Enumerable.Range(1, 4)
            .Select(index => new BattleMoveState { Id = $"move{index}", Pp = 10, MaxPp = 10 })
            .ToList();
        return new BattleContext("battle-gen9randombattle-1")
        {
            SideId = "p1",
            ActiveSlots = Enumerable.Range(0, activeSlots).Select(_ => new BattleActiveSlot { Moves = moves }).ToList()
        };
    }

    /// <summary>
    /// An observation where every action is legal, team slot i is at request index 5 - i, and model move j is
    /// request move 3 - j.
    /// </summary>
    private static BattleObservation CreateObservation()
    {
        var observation = new BattleObservation(84, 39, 81);
        Array.Fill(observation.Mask, true);
        for (var slot = 0; slot < BattleObservation.SlotCount; slot++)
        {
            observation.TeamSlotToSideIndex[slot] = BattleObservation.SlotCount - 1 - slot;
        }

        for (var move = 0; move < BattleObservation.MoveCount; move++)
        {
            observation.MoveSlotToRequestIndex[move] = BattleObservation.MoveCount - 1 - move;
        }

        return observation;
    }

    private void ModelChooses(int action, BattleObservation observation = null)
    {
        observation ??= CreateObservation();
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(observation);
        var logits = new float[ACTION_COUNT];
        logits[action] = 10f;
        _model.Evaluate(observation).Returns((logits, 0.5f));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldSwitchToRequestIndex_WhenModelChoosesSwitch()
    {
        // Arrange: team slot 1 is the 5th Pokémon of the current request
        ModelChooses(1);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Type, Is.EqualTo(BattleDecisionType.Switch));
            Assert.That(decision.Choices, Is.EqualTo(FIFTH_CHOICE));
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldUseRequestMoveIndex_WhenModelChoosesMove()
    {
        // Arrange: model move 0 is the request's 4th move
        ModelChooses(6);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Type, Is.EqualTo(BattleDecisionType.Move));
            Assert.That(decision.Choices, Is.EqualTo(FOURTH_CHOICE));
            Assert.That(decision.UseTerastallize, Is.False);
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldTerastallize_WhenModelChoosesTeraMove()
    {
        // Arrange: action 12 is terastallize + model move 2, the request's 2nd move
        ModelChooses(12);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Type, Is.EqualTo(BattleDecisionType.Move));
            Assert.That(decision.Choices, Is.EqualTo(SECOND_CHOICE));
            Assert.That(decision.UseTerastallize, Is.True);
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldChooseBestLegalAction_WhenBetterActionIsMasked()
    {
        // Arrange
        var observation = CreateObservation();
        Array.Fill(observation.Mask, false);
        observation.Mask[7] = true;
        observation.Mask[8] = true;
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(observation);
        var logits = new float[ACTION_COUNT];
        logits[0] = 50f;
        logits[7] = 1f;
        logits[8] = 2f;
        _model.Evaluate(observation).Returns((logits, 0f));

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert: action 8 is model move 2, the request's 2nd move
        Assert.That(decision.Choices, Is.EqualTo(SECOND_CHOICE));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldPlayNextBestAction_WhenGuardVetoesModelChoice()
    {
        // Arrange: model move 0, Earthquake, already had no effect on Eelektross
        var context = CreateGuardedContext();
        var observation = CreateGuardedObservation();
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(observation);
        var logits = new float[ACTION_COUNT];
        logits[6] = 10f;
        logits[10] = 9f;
        logits[7] = 5f;
        _model.Evaluate(observation).Returns((logits, 0f));

        // Act
        var decision = await _service.GetDecisionAsync(context);

        // Assert: action 7 is model move 1, the request's 3rd move
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Type, Is.EqualTo(BattleDecisionType.Move));
            Assert.That(decision.Choices, Is.EqualTo(THIRD_CHOICE));
            Assert.That(decision.UseTerastallize, Is.False);
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldKeepModelChoice_WhenGuardVetoesEveryLegalAction()
    {
        // Arrange
        var context = CreateGuardedContext();
        var observation = CreateGuardedObservation();
        Array.Fill(observation.Mask, false);
        observation.Mask[6] = true;
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(observation);
        var logits = new float[ACTION_COUNT];
        logits[6] = 10f;
        _model.Evaluate(observation).Returns((logits, 0f));

        // Act
        var decision = await _service.GetDecisionAsync(context);

        // Assert: action 6 is model move 0, the request's 4th move
        Assert.That(decision.Choices, Is.EqualTo(FOURTH_CHOICE));
    }

    private static BattleContext CreateGuardedContext()
    {
        var context = CreateSinglesContext();
        context.Lines.AddRange([
            "|switch|p1a: Sandaconda|Sandaconda, L84|258/258", "|switch|p2a: Eelektross|Eelektross, L87|100/100",
            "|turn|1", "|move|p1a: Sandaconda|Earthquake|p2a: Eelektross",
            "|-immune|p2a: Eelektross|[from] ability: Levitate", "|turn|2"
        ]);
        return context;
    }

    private static BattleObservation CreateGuardedObservation()
    {
        var observation = CreateObservation();
        GUARDED_MOVES.CopyTo(observation.MoveSlotIds, 0);
        return observation;
    }

    private void SimulatorPrefersMoveOne()
    {
        _simulator.IsAvailable.Returns(true);
        var reply = new SimulationReply(
        [
            new SimulationDeterminization(["coil"],
                [
                    [[new SimulationLeaf(["|win|Them"], "p2")]], [[new SimulationLeaf(["|win|Elsa"], "p1")]],
                    [[new SimulationLeaf(["|win|Them"], "p2")]]
                ])
        ], null);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>()).Returns(reply);
    }

    private void ModelPrefersMoveZero()
    {
        var observation = CreateGuardedObservation();
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(observation);
        var logits = Enumerable.Repeat(-10f, ACTION_COUNT).ToArray();
        logits[6] = 5f;
        logits[7] = 4f;
        _model.Evaluate(observation).Returns((logits, 0f));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldNotSearch_WhenTheStrategyIsNotASearchVariant()
    {
        // Arrange
        ModelPrefersMoveZero();
        SimulatorPrefersMoveOne();

        // Act
        var decision = await _service.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert: action 6 is model move 0, the request's 4th move
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Choices, Is.EqualTo(FOURTH_CHOICE));
            Assert.That(_service.CanSearch, Is.False);
            await _simulator.DidNotReceive().SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldPlayTheSearchedAction_WhenTheSimulatorIsAvailable()
    {
        // Arrange: the model prefers move 0, but only move 1's simulated turn wins
        ModelPrefersMoveZero();
        SimulatorPrefersMoveOne();

        // Act
        var decision = await _searchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert: action 7 is model move 1, the request's 3rd move
        Assert.That(decision.Choices, Is.EqualTo(THIRD_CHOICE));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldPlayTheOneTurnSearch_WhenADeepSearchVariantsEngineIsOff()
    {
        // Arrange: the engine turned itself off while the deep search variant was playing
        ModelPrefersMoveZero();
        SimulatorPrefersMoveOne();
        _engine.IsAvailable.Returns(false);

        // Act
        var decision = await _deepSearchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert: action 7 is model move 1, the request's 3rd move, the one-turn search's choice
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Choices, Is.EqualTo(THIRD_CHOICE));
            Assert.That(_deepSearchService.CanSearch, Is.False);
            await _engine.DidNotReceive()
                .SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        }
    }

    private void AssertRecorded(BattleDecisionStrategy strategy, BattleDecisionSource source) =>
        _telemetryService.Received(1).RecordDecision(strategy, source, Arg.Any<TimeSpan>());

    [Test]
    public async Task Test_GetDecisionAsync_ShouldRecordTheModel_WhenTheStrategyDoesNotSearch()
    {
        // Arrange
        ModelChooses(6);

        // Act
        await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        AssertRecorded(BattleDecisionStrategy.GladionV1_22M, BattleDecisionSource.Model);
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldRecordTheOneTurnSearch_WhenItChose()
    {
        // Arrange
        ModelPrefersMoveZero();
        SimulatorPrefersMoveOne();

        // Act
        await _searchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert
        AssertRecorded(BattleDecisionStrategy.GladionV1_22M_Search, BattleDecisionSource.OneTurnSearch);
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldRecordAFallback_WhenADeepSearchVariantsEngineIsOff()
    {
        // Arrange
        ModelPrefersMoveZero();
        SimulatorPrefersMoveOne();
        _engine.IsAvailable.Returns(false);

        // Act
        await _deepSearchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert
        AssertRecorded(BattleDecisionStrategy.GladionV1_22M_DeepSearch, BattleDecisionSource.DeepSearchFallback);
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldRecordTheDeepSearch_WhenTheEngineChose()
    {
        // Arrange
        ModelPrefersMoveZero();
        SimulatorPrefersMoveOne();
        var simulated = await _simulator.SimulateAsync(new JsonObject());
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>())
            .Returns(simulated with { States = [new JsonObject()] });
        _engine.IsAvailable.Returns(true);
        var rows = Enumerable.Repeat(new MctsOptionResult(null, 100, 0.5), 3).ToList();
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new MctsReply([new MctsStateResult(300, 500, rows, [], null)], null));

        // Act
        await _deepSearchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert
        AssertRecorded(BattleDecisionStrategy.GladionV1_22M_DeepSearch, BattleDecisionSource.DeepSearch);
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldRecordThatTheSearchIsUnavailable_WhenTheSimulatorIsOff()
    {
        // Arrange
        ModelPrefersMoveZero();
        _simulator.IsAvailable.Returns(false);

        // Act
        await _searchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert
        AssertRecorded(BattleDecisionStrategy.GladionV1_22M_Search, BattleDecisionSource.SearchUnavailable);
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldRecordTheFailure_WhenTheSearchFails()
    {
        // Arrange
        ModelPrefersMoveZero();
        _simulator.IsAvailable.Returns(true);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("simulator crashed"));

        // Act
        await _searchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert
        AssertRecorded(BattleDecisionStrategy.GladionV1_22M_Search, BattleDecisionSource.SearchFailed);
    }

    [TestCase(true, true, BattleSearchStatus.Working)]
    [TestCase(true, false, BattleSearchStatus.DeepSearchOff)]
    [TestCase(false, true, BattleSearchStatus.Off)]
    public void Test_SearchStatus_ShouldTellWhichToolIsOff_WhenTheStrategySearchesDeep(bool simulator, bool engine,
        BattleSearchStatus expected)
    {
        // Arrange
        _simulator.IsAvailable.Returns(simulator);
        _engine.IsAvailable.Returns(engine);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_deepSearchService.SearchStatus, Is.EqualTo(expected));
            Assert.That(_service.SearchStatus, Is.EqualTo(BattleSearchStatus.NotUsed));
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldPlayTheModelsAction_WhenTheSearchFails()
    {
        // Arrange
        ModelPrefersMoveZero();
        _simulator.IsAvailable.Returns(true);
        _simulator.SimulateAsync(Arg.Any<JsonObject>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("simulator crashed"));

        // Act
        var decision = await _searchService.GetDecisionAsync(new SearchTestBattle().Context);

        // Assert: action 6 is model move 0, the request's 4th move
        Assert.That(decision.Choices, Is.EqualTo(FOURTH_CHOICE));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenModelIsNotLoaded()
    {
        // Arrange
        _model.IsLoaded.Returns(false);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Choices, Is.EqualTo(new[] { FALLBACK_MOVE_CHOICE }));
            _encoder.DidNotReceive().Encode(Arg.Any<BattleContext>());
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenBattleIsDoubles()
    {
        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext(activeSlots: 2));

        // Assert: the calc strategy picks one move per active slot
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Type, Is.EqualTo(BattleDecisionType.Move));
            Assert.That(decision.Choices, Has.Count.EqualTo(2));
            _encoder.DidNotReceive().Encode(Arg.Any<BattleContext>());
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenInTeamPreview()
    {
        // Arrange
        var context = CreateSinglesContext();
        context.TeamPreview = true;
        context.SidePokemon = [new BattlePokemonState { Ident = "p1: Garchomp" }];
        _randomService.NextInt(Arg.Any<int>(), Arg.Any<int>()).Returns(1);

        // Act
        var decision = await _service.GetDecisionAsync(context);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Type, Is.EqualTo(BattleDecisionType.TeamPreview));
            _encoder.DidNotReceive().Encode(Arg.Any<BattleContext>());
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenSwitchActionCannotBeMapped()
    {
        // Arrange: the chosen team slot isn't in the current request
        var observation = CreateObservation();
        observation.TeamSlotToSideIndex[2] = -1;
        ModelChooses(2, observation);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Choices, Is.EqualTo(new[] { FALLBACK_MOVE_CHOICE }));
            _model.Received(1).Evaluate(observation);
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenMoveActionCannotBeMapped()
    {
        // Arrange
        var observation = CreateObservation();
        observation.MoveSlotToRequestIndex[3] = -1;
        ModelChooses(9, observation);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        Assert.That(decision.Choices, Is.EqualTo(new[] { FALLBACK_MOVE_CHOICE }));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenStateCannotBeEncoded()
    {
        // Arrange
        _encoder.Encode(Arg.Any<BattleContext>()).Returns((BattleObservation)null);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Choices, Is.EqualTo(new[] { FALLBACK_MOVE_CHOICE }));
            _model.DidNotReceive().Evaluate(Arg.Any<BattleObservation>());
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenNoActionIsLegal()
    {
        // Arrange
        var observation = CreateObservation();
        Array.Fill(observation.Mask, false);
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(observation);

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision.Choices, Is.EqualTo(new[] { FALLBACK_MOVE_CHOICE }));
            _model.DidNotReceive().Evaluate(Arg.Any<BattleObservation>());
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldFallBack_WhenModelThrows()
    {
        // Arrange
        _encoder.Encode(Arg.Any<BattleContext>()).Returns(CreateObservation());
        _model.Evaluate(Arg.Any<BattleObservation>()).Throws(new InvalidOperationException("onnx failure"));

        // Act
        var decision = await _service.GetDecisionAsync(CreateSinglesContext());

        // Assert
        Assert.That(decision.Choices, Is.EqualTo(new[] { FALLBACK_MOVE_CHOICE }));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldReturnNull_WhenWaitingForOpponent()
    {
        // Arrange
        var context = CreateSinglesContext();
        context.Wait = true;

        // Act
        var decision = await _service.GetDecisionAsync(context);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(decision, Is.Null);
            _encoder.DidNotReceive().Encode(Arg.Any<BattleContext>());
        }
    }

    [Test]
    public void Test_Strategy_ShouldBeTheModelVersionStrategy()
    {
        // Assert
        Assert.That(_service.Strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_22M));
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldReturnNull_WhenBattleIsOver()
    {
        // Arrange
        var context = CreateSinglesContext();
        context.IsBattleOver = true;

        // Act
        var decision = await _service.GetDecisionAsync(context);

        // Assert
        Assert.That(decision, Is.Null);
    }
}
