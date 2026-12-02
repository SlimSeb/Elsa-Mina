using System.Text.Json.Nodes;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Tracking;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// Search at decision time (tools/gladion/search.py, where it was measured): a one-turn lookahead on Showdown's
/// simulator, scored by the model's value head.
/// <list type="number">
/// <item>Our candidates are the model's most likely allowed actions.</item>
/// <item>The simulator rebuilds the position a few times, each with its own guess of the opponent's hidden sets, and
/// plays one turn for each of our candidates against each of the opponent's actions.</item>
/// <item>Each simulated turn is replayed, after the battle's own lines, into a fresh tracked state, encoded and scored
/// like training scores it: the turn's faint reward plus gamma times the model's value (+-1 when it ended the battle).
/// </item>
/// <item>Per guess, the turn is a zero-sum game. The opponent is predicted to play its equilibrium mix, blended with
/// what it chose at its earlier turns in the same matchup (<see cref="OpponentHistory"/>, weighed by
/// <see cref="GladionSearchOptions.HistoryPseudoCount"/>), and each candidate scores its expected value against that.
/// </item>
/// <item>With such history, the candidate with the best score averaged over the guesses is played (the policy's log
/// probability, x <see cref="GladionSearchOptions.PriorWeight"/>, breaks near ties). Without, and with
/// <see cref="GladionSearchOptions.PlayMix"/>, our own equilibrium mix of the game (that same prior bonus added to
/// each candidate's row, so that exact ties go to the model's choice) is averaged over the guesses and played from:
/// a position that always got the same answer could be read by the opponent.</item>
/// </list>
/// </summary>
public class GladionTurnSearch
{
    private const int FIRST_MOVE_ACTION = 6;
    private const int FIRST_TERA_ACTION = 10;
    private const double MIN_PROBABILITY_LOG = 1e-6;

    private readonly IShowdownSimulator _simulator;
    private readonly IBattleMessageParser _parser;
    private readonly GladionSearchOptions _options;

    public GladionTurnSearch(IShowdownSimulator simulator, IBattleMessageParser parser)
        : this(simulator, parser, new GladionSearchOptions())
    {
    }

    public GladionTurnSearch(IShowdownSimulator simulator, IBattleMessageParser parser, GladionSearchOptions options)
    {
        _simulator = simulator;
        _parser = parser;
        _options = options;
    }

    public bool IsAvailable => _simulator.IsAvailable;

    public TimeSpan Timeout => _options.Timeout;

    /// <summary>
    /// The action to play after searching among the <paramref name="allowed"/> ones, or null when there is nothing
    /// to search (a forced switch, a single candidate) or nothing came out of it.
    /// </summary>
    public async Task<int?> ChooseAsync(BattleContext context, float[] logits, bool[] allowed,
        BattleObservation observation, IGladionModel model, IGladionEncoder encoder,
        CancellationToken cancellationToken = default)
    {
        var state = context.Tracked;
        if (!IsAvailable || state.ForceSwitch || state.ActivePokemon == null)
        {
            return null;
        }

        var probabilities = Softmax(logits, allowed);
        var candidates = Candidates(probabilities, context, observation);
        if (candidates.Count < 2)
        {
            return null;
        }

        var request = new JsonObject
        {
            ["position"] = SearchPositionBuilder.Build(context),
            ["ours"] = new JsonArray(candidates.Select(candidate => candidate.Action.DeepClone()).ToArray()),
            ["determinizations"] = _options.Determinizations,
            ["samples"] = _options.Samples,
            ["seed"] = Random.Shared.Next()
        };
        var reply = await _simulator.SimulateAsync(request, cancellationToken);

        var baseLines = context.Lines.Select(line => line.Split('|')).ToList();
        var rootFainted = Fainted(state);
        var history = OpponentHistory.InCurrentMatchup(baseLines, state.PlayerRole);
        var bonus = candidates
            .Select(candidate => _options.PriorWeight * Math.Log(Math.Max(probabilities[candidate.Index],
                MIN_PROBABILITY_LOG)))
            .ToArray();
        var games = new List<GuessGame>();
        foreach (var determinization in reply.Determinizations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var payoff = Payoff(determinization, candidates.Count, context, baseLines, rootFainted, model, encoder);
            var game = Game(payoff, determinization.Theirs, history, bonus);
            if (game != null)
            {
                games.Add(game);
            }
        }

        return Choose(candidates, games, bonus);
    }

    private List<(int Index, JsonObject Action)> Candidates(double[] probabilities, BattleContext context,
        BattleObservation observation)
    {
        var ranked = Enumerable.Range(0, probabilities.Length)
            .Where(action => probabilities[action] > 0)
            .OrderByDescending(action => probabilities[action])
            .Take(_options.TopK)
            .Where((action, rank) => rank == 0 || probabilities[action] >= _options.MinProbability);
        var candidates = new List<(int Index, JsonObject Action)>();
        foreach (var action in ranked)
        {
            if (TrySimulatedAction(action, context, observation, out var simulated))
            {
                candidates.Add((action, simulated));
            }
        }

        return candidates;
    }

    /// <summary>
    /// A compact action as search_sim.js plays it: a switch by name, a move by id.
    /// </summary>
    private static bool TrySimulatedAction(int action, BattleContext context, BattleObservation observation,
        out JsonObject simulated)
    {
        simulated = null;
        if (action < FIRST_MOVE_ACTION)
        {
            var team = context.Tracked.Team;
            if (action < team.Count)
            {
                simulated = new JsonObject
                {
                    ["kind"] = "switch", ["name"] = SearchPositionBuilder.NameOf(team[action].Identifier)
                };
            }

            return simulated != null;
        }

        var move = observation.MoveSlotIds[(action - FIRST_MOVE_ACTION) % BattleObservation.MoveCount];
        if (move == null || PokeEnvNames.SpecialMoves.Contains(move))
        {
            return false;
        }

        simulated = new JsonObject { ["kind"] = "move", ["move"] = move, ["tera"] = action >= FIRST_TERA_ACTION };
        return true;
    }

    private double[,] Payoff(SimulationDeterminization determinization, int candidates, BattleContext context,
        List<string[]> baseLines, (int Ours, int Theirs) rootFainted, IGladionModel model, IGladionEncoder encoder)
    {
        var payoff = new double[candidates, determinization.Theirs.Count];
        for (var a = 0; a < candidates; a++)
        {
            for (var b = 0; b < determinization.Theirs.Count; b++)
            {
                var samples = a < determinization.Leaves.Count && b < determinization.Leaves[a].Count
                    ? determinization.Leaves[a][b]
                    : [];
                var scores = samples
                    .Where(leaf => leaf != null)
                    .Select(leaf => Score(leaf, context, baseLines, rootFainted, model, encoder))
                    .Where(score => score.HasValue)
                    .Select(score => score.Value)
                    .ToList();
                payoff[a, b] = scores.Count > 0 ? scores.Average() : double.NaN;
            }
        }

        return payoff;
    }

    private double? Score(SimulationLeaf leaf, BattleContext context, List<string[]> baseLines,
        (int Ours, int Theirs) rootFainted, IGladionModel model, IGladionEncoder encoder)
    {
        if (leaf.Winner != null)
        {
            if (leaf.Winner == "tie")
            {
                return 0.0;
            }

            return leaf.Winner == context.Tracked.PlayerRole ? 1.0 : -1.0;
        }

        var leafContext = Replay(context.RoomId, baseLines, leaf.Lines);
        var observation = encoder.Encode(leafContext);
        if (observation == null)
        {
            return null;
        }

        var value = model.Evaluate(observation).Value;
        var (ours, theirs) = Fainted(leafContext.Tracked);
        var reward = _options.FaintReward * ((theirs - rootFainted.Theirs) - (ours - rootFainted.Ours));
        return reward + _options.Gamma * value;
    }

    /// <summary>
    /// The battle after the simulated turn: its lines so far, then the turn's, through the same parser as live (the
    /// request stays the last one received, like poke-env's copy in search.py).
    /// </summary>
    private BattleContext Replay(string roomId, List<string[]> baseLines, List<string> simulated)
    {
        var leafContext = new BattleContext(roomId);
        foreach (var parts in baseLines)
        {
            _parser.TryApplyMessage(parts, roomId, leafContext, out _);
        }

        foreach (var line in simulated)
        {
            _parser.TryApplyMessage(line.Split('|'), roomId, leafContext, out _);
        }

        var state = leafContext.Tracked;
        state.ForceSwitch = state.ActivePokemon is { Fainted: true };
        state.Trapped = false;
        if (state.UsedTera)
        {
            state.CanTera = false;
        }

        return leafContext;
    }

    /// <summary>
    /// The game of one guess: each candidate's expected score against the opponent's predicted mix and our equilibrium
    /// mix (with <see cref="GladionSearchOptions.PlayMix"/>, when the prediction is the equilibrium alone); null when no
    /// game can be played. Rows without any valid turn, then columns missing one, are left out.
    /// </summary>
    private GuessGame Game(double[,] payoff, List<string> labels, IReadOnlyDictionary<string, int> history,
        double[] bonus)
    {
        var rows = Enumerable.Range(0, payoff.GetLength(0))
            .Where(a => Enumerable.Range(0, payoff.GetLength(1)).Any(b => !double.IsNaN(payoff[a, b])))
            .ToList();
        var columns = Enumerable.Range(0, payoff.GetLength(1))
            .Where(b => rows.TrueForAll(a => !double.IsNaN(payoff[a, b])))
            .ToList();
        if (rows.Count == 0 || columns.Count == 0)
        {
            return null;
        }

        var game = new double[rows.Count, columns.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            for (var j = 0; j < columns.Count; j++)
            {
                game[i, j] = payoff[rows[i], columns[j]];
            }
        }

        var (_, equilibrium) = ZeroSumSolver.Solve(game, _options.Iterations);
        var (theirs, usesHistory) = Predict(equilibrium, columns.Select(column => labels[column]).ToList(), history);
        var scores = Enumerable.Repeat(double.NaN, payoff.GetLength(0)).ToArray();
        for (var i = 0; i < rows.Count; i++)
        {
            scores[rows[i]] = Enumerable.Range(0, columns.Count).Sum(j => game[i, j] * theirs[j]);
        }

        var ourMix = new double[payoff.GetLength(0)];
        if (_options.PlayMix && !usesHistory)
        {
            var tilted = new double[rows.Count, columns.Count];
            for (var i = 0; i < rows.Count; i++)
            {
                for (var j = 0; j < columns.Count; j++)
                {
                    tilted[i, j] = game[i, j] + bonus[rows[i]];
                }
            }

            var (ours, _) = ZeroSumSolver.Solve(tilted, _options.Iterations);
            for (var i = 0; i < rows.Count; i++)
            {
                ourMix[rows[i]] = ours[i];
            }
        }

        return new GuessGame(scores, ourMix, usesHistory);
    }

    /// <summary>
    /// The opponent's predicted mix over the game's columns: its equilibrium mix, blended with how often it chose each
    /// of them before in this matchup (a "+tera" choice counts for the plain move once it can't terastallize). Whether
    /// any of its history counted.
    /// </summary>
    private (double[] Mix, bool UsesHistory) Predict(double[] equilibrium, List<string> labels,
        IReadOnlyDictionary<string, int> history)
    {
        var counts = new double[labels.Count];
        foreach (var (label, count) in history)
        {
            var column = labels.IndexOf(label);
            if (column < 0 && label.EndsWith(OpponentHistory.TERA_SUFFIX, StringComparison.Ordinal))
            {
                column = labels.IndexOf(label[..^OpponentHistory.TERA_SUFFIX.Length]);
            }

            if (column >= 0)
            {
                counts[column] += count;
            }
        }

        var seen = counts.Sum();
        var weight = seen > 0 ? seen / (seen + _options.HistoryPseudoCount) : 0.0;
        if (weight <= 0)
        {
            return (equilibrium, false);
        }

        return (equilibrium.Select((probability, j) => (1 - weight) * probability + weight * counts[j] / seen)
            .ToArray(), true);
    }

    /// <summary>
    /// The action to play: drawn from our equilibrium mix averaged over the guesses (see the class summary), else the
    /// best score.
    /// </summary>
    private int? Choose(List<(int Index, JsonObject Action)> candidates, List<GuessGame> games, double[] bonus)
    {
        if (_options.PlayMix && games.Count > 0 && !games.Exists(game => game.UsesHistory))
        {
            var drawn = Draw(candidates, games);
            if (drawn != null)
            {
                return drawn;
            }
        }

        return Best(candidates, games.Select(game => game.Scores).ToList(), bonus);
    }

    private int? Draw(List<(int Index, JsonObject Action)> candidates, List<GuessGame> games)
    {
        var mix = Enumerable.Range(0, candidates.Count).Select(a => games.Average(game => game.OurMix[a])).ToArray();
        var kept = Enumerable.Range(0, candidates.Count).Where(a => mix[a] >= _options.MixFloor).ToList();
        if (kept.Count == 0)
        {
            return null;
        }

        var draw = _options.Random.NextDouble() * kept.Sum(a => mix[a]);
        foreach (var a in kept)
        {
            draw -= mix[a];
            if (draw < 0)
            {
                return candidates[a].Index;
            }
        }

        return candidates[kept[^1]].Index;
    }

    private static int? Best(List<(int Index, JsonObject Action)> candidates, List<double[]> perGuess, double[] bonus)
    {
        int? best = null;
        var bestScore = double.NegativeInfinity;
        for (var a = 0; a < candidates.Count; a++)
        {
            var guesses = perGuess.Select(scores => scores[a]).Where(score => !double.IsNaN(score)).ToList();
            if (guesses.Count == 0)
            {
                continue;
            }

            var score = guesses.Average() + bonus[a];
            if (score > bestScore)
            {
                bestScore = score;
                best = candidates[a].Index;
            }
        }

        return best;
    }

    private static (int Ours, int Theirs) Fainted(TrackedBattleState state) =>
        (state.Team.Count(pokemon => pokemon.Fainted), state.OpponentTeam.Count(pokemon => pokemon.Fainted));

    private static double[] Softmax(float[] logits, bool[] allowed)
    {
        var max = logits.Where((_, i) => allowed[i]).DefaultIfEmpty(0f).Max();
        var weights = logits.Select((logit, i) => allowed[i] ? Math.Exp(logit - max) : 0.0).ToArray();
        var total = weights.Sum();
        return weights.Select(weight => total > 0 ? weight / total : 0.0).ToArray();
    }
}
