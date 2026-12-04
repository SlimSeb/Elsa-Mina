using System.Text.Json.Nodes;
using ElsaMina.Logging;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// The deep search (tools/gladion/deep_search.py, where it was measured: keep the two in step): poke-engine's MCTS
/// scores the one-turn search's candidates many turns deep, and the one-turn search breaks ties.
/// <list type="number">
/// <item>The one-turn search's request also asked search_sim.js for its determinizations' states
/// (<see cref="GladionSearchOptions.MctsDeterminizations"/> of them, the first ones its own guesses).</item>
/// <item>gladion-mcts runs MCTS from each state for <see cref="GladionSearchOptions.MctsMilliseconds"/>: our root holds
/// the candidates, the opponent's every action but switches to Pokémon it hasn't revealed; below the root both sides
/// play anything, every node scored by poke-engine's hand-written evaluation relative to the root's.</item>
/// <item>A candidate's deep score is its mean score mapped to the value's [-1, 1], averaged over the states.</item>
/// <item>MCTS decides: among the candidates within <see cref="GladionSearchOptions.TieMargin"/> of the best deep score,
/// the one-turn score (with its prior bonus) decides.</item>
/// <item>Without the opponent's history in the matchup, and with <see cref="GladionSearchOptions.PlayMix"/>, it draws
/// instead, from the one-turn equilibrium mix restricted to the tied candidates: where MCTS sees a clear best it is
/// played, where MCTS can't separate candidates (a guessing game) the one-turn search mixes between them as it does
/// alone.</item>
/// </list>
/// Any failure (an id poke-engine doesn't know, a timeout, an engine crash, too little time left) leaves the choice to
/// the one-turn search.
/// </summary>
public class GladionDeepSearch
{
    /// <summary>What a state's search is given when counting iterations instead of time.</summary>
    private static readonly TimeSpan ITERATIONS_ROUND = TimeSpan.FromSeconds(1);

    /// <summary>Kept free of the engine's search in the decision's time (building and reading the states).</summary>
    private static readonly TimeSpan MARGIN = TimeSpan.FromMilliseconds(500);

    private readonly IMctsEngine _engine;
    private readonly GladionSearchOptions _options;

    public GladionDeepSearch(IMctsEngine engine, GladionSearchOptions options)
    {
        _engine = engine;
        _options = options;
    }

    public bool IsAvailable => _engine.IsAvailable;

    /// <summary>
    /// How long the engine searches the states: <see cref="GladionSearchOptions.MctsThreads"/> at a time.
    /// </summary>
    public TimeSpan Budget
    {
        get
        {
            var threads = Math.Max(1, _options.MctsThreads);
            var rounds = (_options.MctsDeterminizations + threads - 1) / threads;
            var round = _options.MctsIterations > 0
                ? ITERATIONS_ROUND
                : TimeSpan.FromMilliseconds(_options.MctsMilliseconds);
            return round * rounds;
        }
    }

    /// <summary>
    /// The candidate to play (its position in <paramref name="turn"/>), or null to play the one-turn search's choice:
    /// when the deep search fails, or <paramref name="timeLeft"/> in the decision can't hold it.
    /// </summary>
    public async Task<int?> ChooseAsync(OneTurnResult turn, TimeSpan timeLeft,
        CancellationToken cancellationToken = default) =>
        (await SearchAsync(turn, timeLeft, cancellationToken)).Choice;

    /// <summary>
    /// <see cref="ChooseAsync"/> with each candidate's deep score and visit share, or why it fell back.
    /// </summary>
    public async Task<DeepSearchResult> SearchAsync(OneTurnResult turn, TimeSpan timeLeft,
        CancellationToken cancellationToken = default)
    {
        if (turn.States is not { Count: > 0 })
        {
            return FallBack("no state exported");
        }

        var budget = Budget;
        if (timeLeft < budget + 2 * MARGIN)
        {
            return FallBack($"{timeLeft.TotalSeconds:F1} s left in the decision");
        }

        var request = new JsonObject
        {
            ["states"] = new JsonArray(turn.States.Select(state => state.DeepClone()).ToArray()),
            ["ours"] = new JsonArray(turn.Actions.Select(action => action.DeepClone()).ToArray()),
            ["ms"] = _options.MctsMilliseconds,
            ["iterations"] = _options.MctsIterations,
            ["seed"] = Random.Shared.Next(),
            ["threads"] = _options.MctsThreads,
            ["tera_penalty"] = _options.MctsTeraPenalty
        };
        var timeout = 2 * budget + TimeSpan.FromSeconds(1);
        if (timeout > timeLeft - MARGIN)
        {
            timeout = timeLeft - MARGIN;
        }

        MctsReply reply;
        try
        {
            reply = await _engine.SearchAsync(request, timeout, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Log.Warning(exception, "The deep search failed; playing the one-turn search's choice");
            return DeepSearchResult.Failed(exception.Message);
        }

        var results = reply.Results ?? [];
        var (deep, shares, searched) = DeepSearchScores.Score(results, turn.Actions.Count);
        if (searched == 0)
        {
            var errors = results.Select(result => result?.Error).Where(error => error != null).Distinct().ToList();
            return FallBack(errors.Count > 0 ? string.Join(", ", errors) : "no determinization searched");
        }

        var chosen = CandidatePicker.Best(DeepSearchScores.Tiebreak(deep, turn.Scores, _options.TieMargin));
        if (chosen == null)
        {
            return FallBack("no candidate scored") with { Scores = deep, Shares = shares, Searched = searched };
        }

        if (_options.PlayMix && !turn.UsesHistory &&
            CandidatePicker.Draw(DeepSearchScores.Mix(deep, shares, turn.Mix, _options.TieMargin), _options.MixFloor,
                _options.Random) is { } drawn)
        {
            chosen = drawn;
        }

        Log.Debug("Deep search: candidate {Chosen} (the one-turn search's best: {Best}), {Searched} of {States} states " +
                  "searched, {Iterations} iterations", chosen, CandidatePicker.Best(turn.Scores), searched,
            results.Count, results.Sum(result => result?.Iterations ?? 0));
        return new DeepSearchResult(deep, shares, searched, chosen, null);
    }

    private static DeepSearchResult FallBack(string reason)
    {
        Log.Debug("The deep search fell back to the one-turn search: {Reason}", reason);
        return DeepSearchResult.Failed(reason);
    }
}
