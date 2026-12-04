using System.Text.Json.Nodes;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// The one-turn search of a decision before it chooses (search.py's DepthOne), per candidate in the order searched.
/// </summary>
/// <param name="Actions">Our candidates as the simulator and the engine read them.</param>
/// <param name="States">The determinizations' states search_sim.js exported (null unless asked for).</param>
/// <param name="Scores">Each candidate's expected score averaged over the guesses, plus its prior bonus (NaN without
/// any valid turn).</param>
/// <param name="Mix">Our equilibrium mix averaged over the guesses (a guess that leaned on the opponent's history adds
/// zeros).</param>
/// <param name="UsesHistory">Whether a guess's game leaned on the opponent's earlier choices in the matchup.</param>
public sealed record OneTurnResult(
    IReadOnlyList<JsonObject> Actions,
    IReadOnlyList<JsonObject> States,
    double[] Scores,
    double[] Mix,
    bool UsesHistory);
