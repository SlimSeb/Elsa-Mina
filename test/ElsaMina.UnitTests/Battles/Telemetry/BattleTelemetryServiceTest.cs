using System.Diagnostics.Metrics;
using ElsaMina.Battles.Results;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Telemetry;
using ElsaMina.Core.Services.Telemetry;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Telemetry;

[NonParallelizable]
public class BattleTelemetryServiceTest
{
    private static readonly string[] DECISION =
    [
        "battles.decisions 1 gladionv1.1-22m+deep DeepSearch",
        "battles.decision.duration_ms 2000 gladionv1.1-22m+deep"
    ];

    private static readonly string[] RATING =
        ["battles.ladder.elo 2100 gen9randombattle", "battles.ladder.gxe 80 gen9randombattle"];

    private static readonly string[] BATTLE_ENDED = ["battles.ended 1 gen9randombattle gladionv1-22m Won"];

    private static readonly string[] ENGINE_OFF =
        ["battles.search.available 1 simulator", "battles.search.available 0 engine"];

    private IShowdownSimulator _simulator;
    private IMctsEngine _engine;
    private BattleTelemetryService _service;
    private MeterListener _listener;
    private List<string> _measurements;

    [SetUp]
    public void SetUp()
    {
        _simulator = Substitute.For<IShowdownSimulator>();
        _engine = Substitute.For<IMctsEngine>();
        _measurements = [];
        _listener = new MeterListener
        {
            InstrumentPublished = (instrument, listener) =>
            {
                if (instrument.Name.StartsWith("battles.", StringComparison.Ordinal))
                {
                    listener.EnableMeasurementEvents(instrument);
                }
            }
        };
        _listener.SetMeasurementEventCallback<long>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.SetMeasurementEventCallback<int>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) => Add(instrument, value, tags));
        _listener.Start();
        _service = new BattleTelemetryService(_simulator, _engine, Substitute.For<ITelemetryService>());
    }

    [TearDown]
    public void TearDown()
    {
        _listener.Dispose();
        _service.Dispose();
    }

    private void Add<TValue>(Instrument instrument, TValue value, ReadOnlySpan<KeyValuePair<string, object>> tags) =>
        _measurements.Add($"{instrument.Name} {value} {string.Join(" ", tags.ToArray().Select(tag => tag.Value))}");

    [Test]
    public void Test_RecordDecision_ShouldCountAndTimeIt()
    {
        // Act
        _service.RecordDecision(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch, BattleDecisionSource.DeepSearch,
            TimeSpan.FromSeconds(2));

        // Assert
        Assert.That(_measurements, Is.EqualTo(DECISION));
    }

    [Test]
    public void Test_RecordBattleEnded_ShouldCountTheOutcome()
    {
        // Act
        _service.RecordBattleEnded("gen9randombattle", BattleDecisionStrategy.GladionV1_22M, BattleOutcome.Won);

        // Assert
        Assert.That(_measurements, Is.EqualTo(BATTLE_ENDED));
    }

    [Test]
    public void Test_RecordLadderRating_ShouldExportEloAndGxe()
    {
        // Act
        _service.RecordLadderRating("gen9randombattle", 2100, 80);

        // Assert
        Assert.That(_measurements, Is.EqualTo(RATING));
    }

    [Test]
    public void Test_SearchAvailable_ShouldBeZero_WhenAToolIsOff()
    {
        // Arrange
        _simulator.IsAvailable.Returns(true);
        _engine.IsAvailable.Returns(false);

        // Act
        _listener.RecordObservableInstruments();

        // Assert
        Assert.That(_measurements, Is.EqualTo(ENGINE_OFF));
    }
}
