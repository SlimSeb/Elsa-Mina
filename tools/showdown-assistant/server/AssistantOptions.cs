using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// The server's settings: appsettings.json, overridden on the command line (--Model GladionV1_22M,
/// --ShowdownDirectory ~/showdown/node_modules/pokemon-showdown, --MctsEnginePath ~/gladion-mcts,
/// --MctsMilliseconds 3000, --urls http://127.0.0.1:7700). The simulator and the engine are found in tools/gladion
/// when they are left empty.
/// </summary>
public sealed class AssistantOptions : IBattlesConfiguration
{
    private const int MIN_MCTS_MILLISECONDS = 100;

    /// <summary>
    /// What the analysis keeps for the one-turn search (0.5 to 1.5 s) and its margins, past the deep search.
    /// </summary>
    private static readonly TimeSpan ONE_TURN_HEADROOM = TimeSpan.FromSeconds(5);

    /// <summary>
    /// The Gladion model the searches play with, one of the models played with the V2 encoder. Every other model in
    /// Models gets a tab of its own, without search.
    /// </summary>
    public BattleDecisionStrategy Model { get; set; } = BattleDecisionStrategy.GladionV1_1_22M;

    /// <summary>
    /// The pokemon-showdown package the searches simulate on. Empty: tools/gladion/pokemon-showdown when it is there,
    /// else no search.
    /// </summary>
    public string ShowdownDirectory { get; set; } = "";

    /// <summary>
    /// The Node.js executable running the search's simulations. Empty: "node".
    /// </summary>
    public string NodePath { get; set; } = "";

    /// <summary>
    /// The gladion-mcts binary (tools/gladion/mcts) for the deep search, on top of the one-turn search. Empty:
    /// tools/gladion/mcts/target/release/gladion-mcts when it is built, else no deep search.
    /// </summary>
    public string MctsEnginePath { get; set; } = "";

    /// <summary>
    /// How long the engine searches each guess of the opponent's sets, in milliseconds: the longer, the deeper its tree
    /// (1000 is the bot's). The tree grows by about 200 MB a second, per guess searched at once.
    /// </summary>
    public int MctsMilliseconds { get; set; } = 1000;

    /// <summary>
    /// The guesses of the opponent's sets the engine searches at once, each on its own thread (the bot's host: 1). The
    /// 4 guesses take 2 rounds of <see cref="MctsMilliseconds"/> with 2 threads instead of 4.
    /// </summary>
    public int MctsThreads { get; set; } = 2;

    /// <summary>
    /// Unused: the server saves no replays.
    /// </summary>
    public string ReplaysDirectory => "";

    /// <summary>
    /// The searches' settings: the bot's, but always the best score (a draw from the mix would change at each request:
    /// the panel shows the mix instead), the engine's time and threads from these options, and a timeout that holds
    /// both searches.
    /// </summary>
    public GladionSearchOptions SearchOptions()
    {
        var search = new GladionSearchOptions
        {
            PlayMix = false,
            MctsMilliseconds = Math.Max(MIN_MCTS_MILLISECONDS, MctsMilliseconds),
            MctsThreads = Math.Max(1, MctsThreads)
        };
        var timeout = search.MctsBudget + ONE_TURN_HEADROOM;
        return timeout > search.Timeout ? search with { Timeout = timeout } : search;
    }
}
