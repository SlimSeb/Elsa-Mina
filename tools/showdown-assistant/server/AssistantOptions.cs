using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// The server's settings: appsettings.json, overridden on the command line (--Model GladionV1_22M,
/// --ShowdownDirectory ~/showdown/node_modules/pokemon-showdown, --MctsEnginePath ~/gladion-mcts,
/// --urls http://127.0.0.1:7700). The simulator and the engine are found in tools/gladion when they are left empty.
/// </summary>
public sealed class AssistantOptions : IBattlesConfiguration
{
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
    /// The guesses of the opponent's sets the engine searches at once, each on its own thread (the bot's host: 1). Each
    /// one searches for a second with about 200 MB: 2 answers in about 2 s instead of 4.
    /// </summary>
    public int MctsThreads { get; set; } = 2;

    /// <summary>
    /// Unused: the server saves no replays.
    /// </summary>
    public string ReplaysDirectory => "";
}
