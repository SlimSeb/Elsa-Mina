using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// The strategies the panel offers, one tab each, in order: the first model with the deep search, then with the
/// one-turn search, then every model alone, the first one first. The first available one is the default tab.
/// </summary>
public sealed class StrategyCatalog
{
    private const string NAME_PREFIX = "gladionv";
    private const string NO_SIMULATOR = "Needs Showdown's simulator: start the server with --ShowdownDirectory";
    private const string NO_ENGINE = "Needs the gladion-mcts engine: start the server with --MctsEnginePath";
    private const string NOT_LOADED = "The model is not loaded: see the server's log";

    private readonly GladionTurnSearch _search;
    private readonly Dictionary<string, AdviceStrategy> _byName;

    /// <param name="networks">The models, the one the searches play with first.</param>
    /// <param name="search">The one-turn and deep searches.</param>
    public StrategyCatalog(IReadOnlyList<GladionNetwork> networks, GladionTurnSearch search)
    {
        _search = search;
        Primary = networks[0];
        var version = Version(Primary);
        var strategies = new List<AdviceStrategy>();
        if (Primary.Strategy.WithDeepSearch() is { } deep)
        {
            strategies.Add(new AdviceStrategy(deep.GetName(), StrategyKind.Deep, Primary, $"{version} deep",
                $"Gladion v{version} + deep search: poke-engine's MCTS looks many turns ahead and chooses among " +
                "the one-turn search's candidates"));
        }

        if (Primary.Strategy.WithSearch() is { } oneTurn)
        {
            strategies.Add(new AdviceStrategy(oneTurn.GetName(), StrategyKind.Search, Primary, $"{version} search",
                $"Gladion v{version} + one-turn search: Showdown's simulator plays one turn for the model's likeliest " +
                "choices, and the model scores the positions"));
        }

        strategies.AddRange(networks.Select(network => new AdviceStrategy(network.Name, StrategyKind.Model, network,
            $"{Version(network)} raw", $"Gladion v{Version(network)} alone: the model's policy, without search")));
        Strategies = strategies;
        _byName = strategies.ToDictionary(strategy => strategy.Name, StringComparer.Ordinal);
    }

    /// <summary>The model the searches play with, and the advice's probabilities come from.</summary>
    public GladionNetwork Primary { get; }

    public IReadOnlyList<AdviceStrategy> Strategies { get; }

    /// <summary>The one-turn search's name, which the deep search's advice carries for the one-turn tab.</summary>
    public string? OneTurnName => Strategies.FirstOrDefault(strategy => strategy.Kind == StrategyKind.Search)?.Name;

    public bool TryGet(string? name, out AdviceStrategy strategy) =>
        _byName.TryGetValue(name ?? "", out strategy!);

    public IReadOnlyList<StrategyStatus> Statuses() => Strategies.Select(Status).ToList();

    /// <summary>
    /// Whether the strategy can run now: the simulator and the engine turn themselves off after failing too often.
    /// </summary>
    public StrategyStatus Status(AdviceStrategy strategy)
    {
        var message = strategy.Kind switch
        {
            _ when !strategy.Network.Model.IsLoaded => NOT_LOADED,
            StrategyKind.Deep when !_search.IsAvailable => NO_SIMULATOR,
            StrategyKind.Deep when !_search.IsDeepAvailable => NO_ENGINE,
            StrategyKind.Search when !_search.IsAvailable => NO_SIMULATOR,
            _ => null
        };
        return new StrategyStatus(strategy.Name, strategy.Label, strategy.Description, strategy.Kind, message == null,
            message, strategy.Kind == StrategyKind.Model ? null : _search.Timeout.TotalSeconds);
    }

    /// <summary>
    /// The model's version as people say it: "1.1" for gladionv1.1-22m, "1.0" for gladionv1-22m.
    /// </summary>
    private static string Version(GladionNetwork network)
    {
        var name = network.Name;
        var sizeSeparator = name.LastIndexOf('-');
        if (!name.StartsWith(NAME_PREFIX, StringComparison.Ordinal) || sizeSeparator < NAME_PREFIX.Length)
        {
            return name;
        }

        var version = name[NAME_PREFIX.Length..sizeSeparator];
        return version.Contains('.') ? version : $"{version}.0";
    }
}
