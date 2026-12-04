using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Autofac;
using ElsaMina.Battles;
using ElsaMina.Battles.Chat;
using ElsaMina.Battles.Replays;
using ElsaMina.Battles.Results;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Strategies.Prediction;
using ElsaMina.Battles.Tracking;
using ElsaMina.Core;
using ElsaMina.Core.Services.Probabilities;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The whole deep search pipeline, as BattlesModule wires it: protocol lines in BattleService's order, the parser and
/// the tracker, the "+deep" strategy picked by its name, GladionV1_1_22M's ONNX model and encoder, the guard, the
/// one-turn search on Showdown's simulator, gladion-mcts on its exported states, and the /choose sent back, with
/// GladionSearchOptions' defaults (the ones the bot plays with). Only what comes from outside the module is replaced.
/// Needs Node, the pokemon-showdown checkout and gladion-mcts (cargo build --release in tools/gladion/mcts), and takes
/// the whole deep search budget (MctsDeterminizations x MctsMilliseconds).
/// </summary>
public class GladionDeepSearchPipelineTest
{
    private const string ROOM_ID = "battle-gen9randombattle-1";
    private const string DEEP_STRATEGY_NAME = "gladionv1.1-22m+deep";
    private const int TURN_2_RQID = 2;

    /// <summary>Anything legal in turn 2's request but Earthquake (move 1, the guard vetoes it after Levitate).</summary>
    private const string CHOICE_PATTERN = @"^/choose (move [2-4]( terastallize)?|switch 2)\|2$";

    private static readonly string[] CLODSIRE_MOVES = ["earthquake", "toxic", "recover", "haze"];

    /// <summary>
    /// The start of the battle and its turn 1, as Showdown sends them to our side (p1, exact HP for our Pokémon): our
    /// Sandaconda's Earthquake fails on Eelektross's Levitate, Eelektross answers with Drain Punch (its Bulky Setup
    /// set). Turn 1's request is left out: every request is a deep search.
    /// </summary>
    private static readonly string[] BATTLE_LINES =
    [
        "|init|battle",
        "|title|Elsa vs. Rival",
        "|gametype|singles",
        "|player|p1|Elsa|lusamine|1500",
        "|player|p2|Rival|2|1500",
        "|gen|9",
        "|tier|[Gen 9] Random Battle",
        "|rated|",
        "|",
        "|teamsize|p1|2",
        "|teamsize|p2|6",
        "|start",
        "|switch|p1a: Sandaconda|Sandaconda, L84, M|200/258",
        "|switch|p2a: Eelektross|Eelektross, L87, F|100/100",
        "|turn|1",
        "|",
        "|move|p1a: Sandaconda|Earthquake|p2a: Eelektross",
        "|-immune|p2a: Eelektross|[from] ability: Levitate",
        "|move|p2a: Eelektross|Drain Punch|p1a: Sandaconda",
        "|-damage|p1a: Sandaconda|140/258",
        "|",
        "|-heal|p1a: Sandaconda|156/258|[from] item: Leftovers",
        "|upkeep",
        "|turn|2"
    ];

    private readonly List<(JsonObject Request, Task<MctsReply> Reply)> _searches = [];
    private MctsEngine _realEngine;
    private IBot _bot;
    private IContainer _container;

    [SetUp]
    public void SetUp()
    {
        var configuration = Substitute.For<IBattlesConfiguration>();
        configuration.ShowdownDirectory.Returns(GladionToolsPaths.Showdown);
        configuration.NodePath.Returns("");
        configuration.MctsEnginePath.Returns(GladionToolsPaths.MctsEngine);
        configuration.ReplaysDirectory.Returns("");
        _realEngine = new MctsEngine(configuration);
        _bot = Substitute.For<IBot>();

        var builder = new ContainerBuilder();
        builder.RegisterModule<BattlesModule>();
        // What BattlesModule takes from the rest of the bot
        builder.RegisterInstance(configuration).As<IBattlesConfiguration>();
        builder.RegisterInstance(TestBattleDex.Instance).As<IBattleDex>().ExternallyOwned();
        builder.RegisterInstance(Substitute.For<IRandomService>()).As<IRandomService>();
        builder.RegisterInstance(Substitute.For<IOpponentMovesPredictor>()).As<IOpponentMovesPredictor>();
        builder.RegisterInstance(_bot).As<IBot>();
        builder.RegisterInstance(Substitute.For<ILadderingService>()).As<ILadderingService>();
        builder.RegisterInstance(Substitute.For<IBattleResultsService>()).As<IBattleResultsService>();
        builder.RegisterInstance(Substitute.For<IReplaySavingService>()).As<IReplaySavingService>();
        builder.RegisterInstance(Substitute.For<IBattleChatService>()).As<IBattleChatService>();
        // The real engine, its searches recorded
        builder.RegisterInstance(RecordingEngine()).As<IMctsEngine>();
        _container = builder.Build();

        Assume.That(_container.Resolve<IShowdownSimulator>().IsAvailable && _realEngine.IsAvailable,
            "needs Node, the pokemon-showdown checkout and gladion-mcts (cargo build --release in tools/gladion/mcts)");
    }

    [TearDown]
    public void TearDown()
    {
        _container.Dispose();
        _realEngine.Dispose();
    }

    private IMctsEngine RecordingEngine()
    {
        var engine = Substitute.For<IMctsEngine>();
        engine.IsAvailable.Returns(_ => _realEngine.IsAvailable);
        engine.SearchAsync(Arg.Any<JsonObject>(), Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                var request = call.ArgAt<JsonObject>(0);
                var reply = _realEngine.SearchAsync(request, call.ArgAt<TimeSpan>(1), call.ArgAt<CancellationToken>(2));
                _searches.Add((request, reply));
                return reply;
            });
        return engine;
    }

    /// <summary>
    /// Turn 2's request: Sandaconda (Earthquake, Rock Blast, Glare, Coil) at 156/258 after Drain Punch and Leftovers,
    /// Clodsire in the back.
    /// </summary>
    private static string Turn2RequestLine()
    {
        var stats = new { atk = 250, def = 260, spa = 150, spd = 160, spe = 170 };
        var pokemon = new object[]
        {
            new
            {
                ident = "p1: Sandaconda", details = "Sandaconda, L84, M", condition = "156/258", active = true,
                stats, moves = SearchTestBattle.SANDACONDA_MOVES, baseAbility = "shedskin", item = "leftovers",
                pokeball = "pokeball", ability = "shedskin", teraType = "Water", terastallized = ""
            },
            new
            {
                ident = "p1: Clodsire", details = "Clodsire, L82, F", condition = "300/300", active = false,
                stats, moves = CLODSIRE_MOVES, baseAbility = "waterabsorb", item = "leftovers",
                pokeball = "pokeball", ability = "waterabsorb", teraType = "Flying", terastallized = ""
            }
        };
        var request = new
        {
            active = new[]
            {
                new
                {
                    moves = SearchTestBattle.SANDACONDA_MOVES.Select(move => new
                    {
                        move, id = move, pp = move == "earthquake" ? 15 : 16, maxpp = 16, target = "normal",
                        disabled = false
                    }),
                    canTerastallize = "Water"
                }
            },
            side = new { name = "Elsa", id = "p1", pokemon },
            rqid = TURN_2_RQID
        };
        return $"|request|{JsonSerializer.Serialize(request)}";
    }

    private List<string> SentChoices() => _bot.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(IBot.Say))
        .Select(call => (string)call.GetArguments()[1])
        .Where(message => message.StartsWith("/choose", StringComparison.Ordinal))
        .ToList();

    [Test]
    public async Task Test_HandleMessageAsync_ShouldChooseWithTheDeepSearch_WhenPlayingAGladionDeepSearchStrategy()
    {
        // Arrange
        var battleService = _container.Resolve<IBattleService>();
        var isStrategySet = _container.Resolve<IBattleDecisionManager>()
            .TrySetStrategy(DEEP_STRATEGY_NAME, out var strategy);
        var timeout = _container.Resolve<GladionTurnSearch>().Timeout;
        var defaults = new GladionSearchOptions();
        foreach (var line in BATTLE_LINES)
        {
            await battleService.HandleMessageAsync(line.Split('|'), ROOM_ID);
        }

        var stopwatch = Stopwatch.StartNew();

        // Act
        await battleService.HandleMessageAsync(Turn2RequestLine().Split('|'), ROOM_ID);
        stopwatch.Stop();

        // Assert: one legal choice, Earthquake vetoed, through one deep search, within the decision's time
        var choices = SentChoices();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(isStrategySet, Is.True, $"{DEEP_STRATEGY_NAME} should be offered");
            Assert.That(strategy, Is.EqualTo(BattleDecisionStrategy.GladionV1_1_22M_DeepSearch));
            Assert.That(choices, Has.Count.EqualTo(1));
            Assert.That(choices, Has.All.Match(CHOICE_PATTERN));
            Assert.That(_searches, Has.Count.EqualTo(1), "the deep search should run, not fall back");
            Assert.That(stopwatch.Elapsed, Is.LessThan(timeout));
        }

        // Assert: every exported state searched with the bot's settings
        var (request, pendingReply) = _searches[0];
        var reply = await pendingReply;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(request["states"].AsArray(), Has.Count.EqualTo(defaults.MctsDeterminizations));
            Assert.That(request["ms"].GetValue<int>(), Is.EqualTo(defaults.MctsMilliseconds));
            Assert.That(reply.Error, Is.Null);
            Assert.That(reply.Results, Has.Count.EqualTo(defaults.MctsDeterminizations));
            Assert.That(reply.Results.Select(result => result.Error), Has.All.Null);
            Assert.That(reply.Results.Select(result => result.Iterations), Has.All.Positive);
        }

        await TestContext.Out.WriteLineAsync(
            $"{choices[0]} in {stopwatch.ElapsedMilliseconds} ms (timeout {timeout.TotalMilliseconds} ms), states: " +
            string.Join(", ", reply.Results.Select(result => $"{result.Iterations} iterations in {result.Milliseconds:F0} ms")));
    }
}
