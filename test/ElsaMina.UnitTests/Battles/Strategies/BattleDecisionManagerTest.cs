using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Strategies.Prediction;
using ElsaMina.Battles.Strategies.Search;
using ElsaMina.Battles.Telemetry;
using ElsaMina.Battles.Tracking;
using ElsaMina.Core.Services.Probabilities;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies;

[TestFixture]
public class BattleDecisionManagerTest
{
    private static readonly BattleDecisionStrategy[] REGISTERED_STRATEGIES =
    [
        BattleDecisionStrategy.DamageCalc, BattleDecisionStrategy.GladionV1_22M,
        BattleDecisionStrategy.GladionV1_1_22M, BattleDecisionStrategy.GladionV1_22M_Search,
        BattleDecisionStrategy.GladionV1_1_22M_Search, BattleDecisionStrategy.GladionV1_22M_DeepSearch,
        BattleDecisionStrategy.GladionV1_1_22M_DeepSearch
    ];

    private CalcBasedBattleDecisionService _calcService;
    private GladionActionGuard _guard;
    private GladionTurnSearch _search;
    private GladionBattleDecisionService _gladionV1Service;
    private GladionBattleDecisionService _gladionV1SearchService;
    private GladionBattleDecisionService _gladionV11Service;
    private GladionBattleDecisionService _gladionV11SearchService;
    private GladionBattleDecisionService _gladionV11DeepSearchService;
    private IShowdownSimulator _simulator;
    private IMctsEngine _engine;
    private BattleDecisionManager _manager;

    [SetUp]
    public void SetUp()
    {
        var opponentMovesPredictor = Substitute.For<IOpponentMovesPredictor>();
        var randomService = Substitute.For<IRandomService>();
        var searchAlgorithm = Substitute.For<IBattleSearchAlgorithm>();

        _calcService = new CalcBasedBattleDecisionService(randomService, opponentMovesPredictor, searchAlgorithm);
        _guard = new GladionActionGuard(Substitute.For<IBattleDex>());
        _simulator = Substitute.For<IShowdownSimulator>();
        _simulator.IsAvailable.Returns(true);
        _engine = Substitute.For<IMctsEngine>();
        _engine.IsAvailable.Returns(true);
        _search = new GladionTurnSearch(_simulator, Substitute.For<IBattleMessageParser>(), _engine);

        // As BattlesModule registers them: each model alone, with search and with the deep search
        _gladionV1Service = Service(BattleDecisionStrategy.GladionV1_22M, "GladionV1_22M");
        _gladionV1SearchService = Service(BattleDecisionStrategy.GladionV1_22M_Search, "GladionV1_22M");
        _gladionV11Service = Service(BattleDecisionStrategy.GladionV1_1_22M, "GladionV1_1_22M");
        _gladionV11SearchService = Service(BattleDecisionStrategy.GladionV1_1_22M_Search, "GladionV1_1_22M");
        _gladionV11DeepSearchService = Service(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch, "GladionV1_1_22M");
        _manager = new BattleDecisionManager(_calcService,
        [
            _gladionV1Service, _gladionV1SearchService, _gladionV11Service, _gladionV11SearchService,
            Service(BattleDecisionStrategy.GladionV1_22M_DeepSearch, "GladionV1_22M"), _gladionV11DeepSearchService
        ]);
    }

    private GladionBattleDecisionService Service(BattleDecisionStrategy strategy, string model) =>
        new(Substitute.For<IGladionModel>(), Substitute.For<IGladionEncoder>(), _calcService, _guard, _search,
            Substitute.For<IBattleTelemetryService>(),
            new GladionModelOptions(strategy, $"Models/{model}", strategy.IsSearch(), strategy.IsDeepSearch()));

    [Test]
    public void Test_TrySetStrategy_ShouldSwitchToTheSearchVariant_WhenInputNamesIt()
    {
        // Arrange
        _manager.ActiveStrategy = BattleDecisionStrategy.DamageCalc;

        // Act
        var result = _manager.TrySetStrategy("gladionv1-22m+search", out var strategy);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_22M_Search));
            Assert.That(_manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_22M_Search));
            Assert.That(((GladionBattleDecisionService)_manager.GetCurrentService()).CanSearch, Is.True);
        }
    }

    [Test]
    public void Test_TrySetStrategy_ShouldRefuseTheSearchVariants_WhenTheSimulatorIsMissing()
    {
        // Arrange
        _simulator.IsAvailable.Returns(false);

        // Act
        var result = _manager.TrySetStrategy("gladionv1-22m+search", out _);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.False);
            Assert.That(_manager.AvailableStrategies.Where(strategy => strategy.IsSearch()), Is.Empty);
            Assert.That(_manager.AvailableStrategies, Does.Contain(BattleDecisionStrategy.GladionV1_22M));
        }
    }

    [Test]
    public void Test_TrySetStrategy_ShouldSwitchToTheDeepSearchVariant_WhenInputNamesIt()
    {
        // Act
        var result = _manager.TrySetStrategy("gladionv1.1-22m+deep", out var strategy);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch));
            Assert.That(_manager.GetCurrentService(), Is.SameAs(_gladionV11DeepSearchService));
            Assert.That(_gladionV11DeepSearchService.CanSearch, Is.True);
        }
    }

    [Test]
    public void Test_TrySetStrategy_ShouldRefuseOnlyTheDeepSearchVariants_WhenTheEngineIsMissing()
    {
        // Arrange
        _engine.IsAvailable.Returns(false);

        // Act
        var result = _manager.TrySetStrategy("gladionv1.1-22m+deep", out _);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.False);
            Assert.That(_manager.AvailableStrategies.Where(strategy => strategy.IsDeepSearch()), Is.Empty);
            Assert.That(_manager.AvailableStrategies, Does.Contain(BattleDecisionStrategy.GladionV1_1_22M_Search));
        }
    }

    [Test]
    public void Test_ActiveStrategy_ShouldDefaultToGladionV11WithTheDeepSearch()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch));
            Assert.That(_manager.GetCurrentService(), Is.SameAs(_gladionV11DeepSearchService));
        }
    }

    [Test]
    public void Test_ActiveStrategy_ShouldDefaultToGladionV11WithSearch_WhenTheEngineIsMissing()
    {
        // Arrange
        _engine.IsAvailable.Returns(false);

        // Act
        var manager = new BattleDecisionManager(_calcService,
            [_gladionV11Service, _gladionV11SearchService, _gladionV11DeepSearchService]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_Search));
            Assert.That(manager.GetCurrentService(), Is.SameAs(_gladionV11SearchService));
        }
    }

    [Test]
    public void Test_GetCurrentService_ShouldReturnCalcService_WhenActiveGladionModelIsNotRegistered()
    {
        // Arrange
        var manager = new BattleDecisionManager(_calcService, []);

        // Assert
        Assert.That(manager.GetCurrentService(), Is.SameAs(_calcService));
    }

    [Test]
    public void Test_TrySetStrategy_ShouldSwitchToDamageCalc_WhenInputIsCalc()
    {
        // Act
        var result = _manager.TrySetStrategy("calc", out var strategy);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.DamageCalc));
            Assert.That(_manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.DamageCalc));
            Assert.That(_manager.GetCurrentService(), Is.SameAs(_calcService));
        }
    }

    [TestCase("gladionv1-22m")]
    [TestCase(" GladionV1-22M ")]
    public void Test_TrySetStrategy_ShouldSwitchToGladionV1_WhenInputNamesIt(string input)
    {
        // Act
        var result = _manager.TrySetStrategy(input, out var strategy);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_22M));
            Assert.That(_manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_22M));
            Assert.That(_manager.GetCurrentService(), Is.SameAs(_gladionV1Service));
        }
    }

    [TestCase("gladionv1.1-22m")]
    [TestCase("gladion")]
    public void Test_TrySetStrategy_ShouldSwitchToGladionV11_WhenInputNamesItOrAsksForTheLatest(string input)
    {
        // Act
        var result = _manager.TrySetStrategy(input, out var strategy);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.True);
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M));
            Assert.That(_manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M));
            Assert.That(_manager.GetCurrentService(), Is.SameAs(_gladionV11Service));
        }
    }

    [Test]
    public void Test_TrySetStrategy_ShouldReturnFalse_WhenGladionVersionIsNotRegistered()
    {
        // Arrange
        var manager = new BattleDecisionManager(_calcService, []);

        // Act
        var result = manager.TrySetStrategy("gladionv1-22m", out _);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.False);
            Assert.That(manager.AvailableStrategies, Does.Not.Contain(BattleDecisionStrategy.GladionV1_22M));
            Assert.That(manager.TrySetStrategy("gladion", out _), Is.False);
        }
    }

    [Test]
    public void Test_AvailableStrategies_ShouldListEveryRegisteredStrategy()
    {
        // Assert
        Assert.That(_manager.AvailableStrategies, Is.EqualTo(REGISTERED_STRATEGIES));
    }

    [Test]
    public void Test_TrySetStrategy_ShouldReturnFalse_WhenInputIsInvalid()
    {
        // Act
        var result = _manager.TrySetStrategy("nonexistent_strategy", out var strategy);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.False);
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch));
            Assert.That(_manager.ActiveStrategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch));
        }
    }

    [Test]
    public async Task Test_GetDecisionAsync_ShouldDelegateToActiveService()
    {
        // Arrange
        _manager.ActiveStrategy = BattleDecisionStrategy.DamageCalc;
        var context = new BattleContext("battle-gen9ou-1") { IsBattleOver = true };

        // Act
        var decision = await _manager.GetDecisionAsync(context);

        // Assert
        Assert.That(decision, Is.Null);
    }
}
