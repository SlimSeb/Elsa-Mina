using System.Text.Json.Nodes;
using ElsaMina.Battles.Strategies.GladionSearch;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The deep search's time and fallbacks on a one-turn search made by hand (GladionTurnSearchTest plays it on a battle).
/// </summary>
public class GladionDeepSearchTest
{
    // The engine's reply in SetUp: mean scores 0.3 and 0.7 on [-1, 1], 100 and 900 of the visits
    private static readonly double[] DEEP_SCORES = [-0.4, 0.4];
    private static readonly double[] VISIT_SHARES = [0.1, 0.9];

    private IMctsEngine _engine;

    [SetUp]
    public void SetUp()
    {
        _engine = Substitute.For<IMctsEngine>();
        _engine.IsAvailable.Returns(true);
        var rows = new List<MctsOptionResult> { new(null, 100, 0.3), new(null, 900, 0.7) };
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(new MctsReply([new MctsStateResult(1000, 500, rows, [], null)], null));
    }

    private static OneTurnResult Turn(IReadOnlyList<JsonObject> states = null) =>
        new([new JsonObject { ["kind"] = "move", ["move"] = "earthquake" }, new JsonObject { ["kind"] = "move", ["move"] = "rockblast" }],
            states ?? [new JsonObject { ["us"] = "p1" }], [0.5, 0.1], [0.0, 0.0], true);

    [Test]
    [TestCase(4, 1, 500, 0, 2000)]
    [TestCase(4, 2, 500, 0, 1000)]
    [TestCase(3, 2, 500, 0, 1000)]
    [TestCase(4, 1, 500, 2000, 4000)]
    public void Test_Budget_ShouldBeTheRoundsOfStatesSearchedAtOnce(int determinizations, int threads,
        int milliseconds, int iterations, int expectedMilliseconds)
    {
        // Arrange
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions
        {
            MctsDeterminizations = determinizations, MctsThreads = threads, MctsMilliseconds = milliseconds,
            MctsIterations = iterations
        });

        // Act & Assert
        Assert.That(search.Budget, Is.EqualTo(TimeSpan.FromMilliseconds(expectedMilliseconds)));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldPlayMctsBest()
    {
        // Arrange
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions());

        // Act
        var chosen = await search.ChooseAsync(Turn(), TimeSpan.FromSeconds(8));

        // Assert
        Assert.That(chosen, Is.EqualTo(1));
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldGiveTheEngineNoMoreThanTheDecisionsTimeLeft()
    {
        // Arrange: 4 x 500 ms; the engine would get 2 x 2 + 1 s, the decision has 4 s left
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions { MctsMilliseconds = 500 });

        // Act
        await search.ChooseAsync(Turn(), TimeSpan.FromSeconds(4));

        // Assert
        await _engine.Received(1).SearchAsync(Arg.Any<JsonObject>(), TimeSpan.FromSeconds(3.5),
            Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldFallBack_WhenTheDecisionHasTooLittleTimeLeft()
    {
        // Arrange
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions());

        // Act
        var chosen = await search.ChooseAsync(Turn(), TimeSpan.FromSeconds(2.5));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(chosen, Is.Null);
            await _engine.DidNotReceive()
                .SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ChooseAsync_ShouldFallBack_WhenTheSimulatorExportedNoState()
    {
        // Arrange
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions());

        // Act
        var chosen = await search.ChooseAsync(Turn([]), TimeSpan.FromSeconds(8));

        // Assert
        Assert.That(chosen, Is.Null);
    }

    [Test]
    public void Test_ChooseAsync_ShouldLetACancellationThrough()
    {
        // Arrange: the battle ended while the engine searched
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        _engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromCanceled<MctsReply>(cancellation.Token));
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions());

        // Act & Assert
        Assert.That(() => search.ChooseAsync(Turn(), TimeSpan.FromSeconds(8), cancellation.Token),
            Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task Test_SearchAsync_ShouldReportEachCandidatesDeepScoreAndVisitShare()
    {
        // Arrange
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions());

        // Act
        var result = await search.SearchAsync(Turn(), TimeSpan.FromSeconds(8));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Scores, Is.EqualTo(DEEP_SCORES).Within(1e-9));
            Assert.That(result.Shares, Is.EqualTo(VISIT_SHARES).Within(1e-9));
            Assert.That(result.Searched, Is.EqualTo(1));
            Assert.That(result.Choice, Is.EqualTo(1));
            Assert.That(result.Failure, Is.Null);
        }
    }

    [Test]
    public async Task Test_SearchAsync_ShouldSayWhyItFellBack_WhenTheDecisionHasTooLittleTimeLeft()
    {
        // Arrange
        var search = new GladionDeepSearch(_engine, new GladionSearchOptions());

        // Act
        var result = await search.SearchAsync(Turn(), TimeSpan.FromSeconds(2.5));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.Choice, Is.Null);
            Assert.That(result.Failure, Does.EndWith("left in the decision"));
        }
    }
}
