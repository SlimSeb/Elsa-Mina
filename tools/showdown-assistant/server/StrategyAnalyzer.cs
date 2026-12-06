using ElsaMina.Battles;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Logging;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// Runs one strategy on the decision a room waits for, when its tab is shown: a model alone, or the first model's
/// one-turn or deep search, as GladionBattleDecisionService would, and describes its whole spread rather than only the
/// action it plays. It works on its own copy of the battle, so the room keeps receiving lines meanwhile.
/// </summary>
public sealed class StrategyAnalyzer
{
    private const string SEARCH_LEGEND = "Bars: equilibrium mix · scores: value one turn ahead";
    private const string HISTORY_LEGEND = "Answers the opponent's earlier choices in this matchup · " +
                                          "scores: value one turn ahead";
    private const string DEEP_LEGEND = "Bars: MCTS visits · scores: MCTS, many turns ahead";
    private const string NOTHING_TO_SEARCH = "Nothing to search (a forced switch, or a single choice): the model's " +
                                             "own choice.";

    private readonly IBattleMessageParser _parser;
    private readonly GladionTurnSearch _search;
    private readonly StrategyCatalog _catalog;

    public StrategyAnalyzer(IBattleMessageParser parser, GladionTurnSearch search, StrategyCatalog catalog)
    {
        _parser = parser;
        _search = search;
        _catalog = catalog;
    }

    /// <param name="roomId">The room.</param>
    /// <param name="strategy">The strategy to run, available.</param>
    /// <param name="pending">The decision, as the first model saw it.</param>
    /// <param name="lines">The room's lines up to the decision.</param>
    /// <param name="cancellationToken">The request's.</param>
    public async Task<StrategyAdvice> AnalyzeAsync(string roomId, AdviceStrategy strategy, PendingDecision pending,
        IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        var advice = new StrategyAdvice
        {
            RoomId = roomId, Rqid = pending.Rqid, Strategy = strategy.Name, Status = AnalysisStatus.Analyzed,
            Value = pending.Value
        };
        try
        {
            return strategy.Kind == StrategyKind.Model
                ? AnalyzeModel(advice, strategy.Network, pending, lines)
                : await SearchAsync(advice, strategy, pending, lines, cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return advice with { Status = AnalysisStatus.Failed, Message = "The search ran out of time" };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Warning(exception, "{Strategy} failed in {Room}", strategy.Name, roomId);
            return advice with { Status = AnalysisStatus.Failed, Message = exception.Message };
        }
    }

    /// <summary>
    /// A model's policy. The first model's comes with the decision; another one encodes the battle with its own
    /// encoder.
    /// </summary>
    private StrategyAdvice AnalyzeModel(StrategyAdvice advice, GladionNetwork network, PendingDecision pending,
        IReadOnlyList<string> lines)
    {
        if (network == _catalog.Primary)
        {
            return Policy(advice, pending.Observation.Mask, pending.Logits, pending.Allowed);
        }

        var observation = network.Encoder.Encode(Replay(advice.RoomId, lines));
        if (observation == null || !observation.Mask.Any(legal => legal))
        {
            return advice with { Status = AnalysisStatus.Failed, Message = "The model cannot read this position" };
        }

        var (logits, value) = network.Model.Evaluate(observation);
        return Policy(advice with { Value = value }, observation.Mask, logits, pending.Allowed);
    }

    /// <summary>
    /// Every legal action with its probability; the most likely one the guard allows is the advice.
    /// </summary>
    private static StrategyAdvice Policy(StrategyAdvice advice, bool[] mask, float[] logits, bool[] allowed)
    {
        var probabilities = PolicyMath.Softmax(logits, mask);
        var candidates = mask.Select((legal, action) => legal && allowed[action]).ToArray();
        return advice with
        {
            Kind = StrategyKind.Model,
            Best = PolicyMath.Best(logits, candidates),
            Rows = Enumerable.Range(0, mask.Length)
                .Where(action => mask[action])
                .Select(action => new SpreadEntry(action, probabilities[action], null, null))
                .ToList()
        };
    }

    private async Task<StrategyAdvice> SearchAsync(StrategyAdvice advice, AdviceStrategy strategy,
        PendingDecision pending, IReadOnlyList<string> lines, CancellationToken cancellationToken)
    {
        var deep = strategy.Kind == StrategyKind.Deep;
        var network = strategy.Network;
        var context = Replay(advice.RoomId, lines);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(_search.Timeout);
        var report = await _search.SearchAsync(context, pending.Logits, pending.Allowed, pending.Observation,
            (network.Model, network.Encoder), deep, timeout.Token);
        if (report == null)
        {
            return Policy(advice with { Status = AnalysisStatus.Skipped, Message = NOTHING_TO_SEARCH },
                pending.Observation.Mask, pending.Logits, pending.Allowed);
        }

        var oneTurn = OneTurn(advice with { Strategy = _catalog.OneTurnName ?? strategy.Name }, report);
        if (!deep)
        {
            return oneTurn with { Strategy = strategy.Name };
        }

        var result = report.Deep;
        if (result?.Choice is not { } chosen)
        {
            return oneTurn with
            {
                Strategy = strategy.Name,
                Message = $"The deep search fell back on the one-turn search: {result?.Failure ?? "no engine"}.",
                OneTurn = oneTurn
            };
        }

        var turn = report.OneTurn;
        // The same rule the deep search chose with
        var tied = DeepSearchScores.Tied(result.Scores, _search.TieMargin);
        return advice with
        {
            Kind = StrategyKind.Deep,
            Best = report.Candidates[chosen],
            Legend = DEEP_LEGEND,
            Rows = report.Candidates
                .Select((action, i) => new SpreadEntry(action, result.Shares[i], Finite(result.Scores[i]),
                    Finite(turn.Scores[i])))
                .ToList(),
            Tied = tied.Count(isTied => isTied) > 1 ? report.Candidates.Where((_, i) => tied[i]).ToList() : [],
            TieMargin = _search.TieMargin,
            UsesHistory = turn.UsesHistory,
            OneTurn = oneTurn
        };
    }

    /// <summary>
    /// The one-turn search: its best score is the advice (what the bot's search plays when it answers the opponent's
    /// history, or doesn't mix), its equilibrium mix the spread, all of it on that best answer when it answered the
    /// opponent's history.
    /// </summary>
    private static StrategyAdvice OneTurn(StrategyAdvice advice, TurnSearchReport report)
    {
        var turn = report.OneTurn;
        var best = CandidatePicker.Best(turn.Scores);
        var total = turn.Mix.Sum();
        return advice with
        {
            Kind = StrategyKind.Search,
            Best = best is { } position ? report.Candidates[position] : null,
            Legend = turn.UsesHistory ? HISTORY_LEGEND : SEARCH_LEGEND,
            Rows = report.Candidates
                .Select((action, i) => new SpreadEntry(action, Share(i), Finite(turn.Scores[i]), null))
                .ToList(),
            UsesHistory = turn.UsesHistory
        };

        double Share(int candidate)
        {
            if (total > 0 && !turn.UsesHistory)
            {
                return turn.Mix[candidate] / total;
            }

            return candidate == best ? 1 : 0;
        }
    }

    private static double? Finite(double score) => double.IsFinite(score) ? score : null;

    private BattleContext Replay(string roomId, IReadOnlyList<string> lines)
    {
        var context = new BattleContext(roomId);
        foreach (var line in lines)
        {
            context.Lines.Add(line);
            _parser.TryApplyMessage(line.Split('|'), roomId, context, out _);
        }

        return context;
    }
}
