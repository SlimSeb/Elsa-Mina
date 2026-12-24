using System.Diagnostics;
using ElsaMina.Logging;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Telemetry;

namespace ElsaMina.Battles.Strategies.Gladion;

/// <summary>
/// Plays singles (gen9 random battles) with a Gladion network exported to ONNX: one instance per model version,
/// each with its own model and encoder (see BattlesModule). It plays the most likely legal action, unless
/// <see cref="GladionActionGuard"/> vetoes it (a move that already had no effect...): then the most likely action
/// left. A model's search variant (<see cref="GladionModelOptions.Search"/>) searches one turn ahead on Showdown's
/// simulator among the actions the guard allows and plays what the search finds best (<see cref="GladionTurnSearch"/>);
/// its deep search variant (<see cref="GladionModelOptions.DeepSearch"/>) lets poke-engine's MCTS choose among the
/// search's candidates (<see cref="GladionDeepSearch"/>).
/// Falls back to the damage-calc strategy when the model isn't loaded, the state can't
/// be encoded (doubles, team preview) or the chosen action can't be mapped.
/// </summary>
public class GladionBattleDecisionService : IBattleDecisionService
{
    private const int FirstMoveAction = 6;
    private const int FirstTeraAction = 10;

    private readonly IGladionModel _model;
    private readonly IGladionEncoder _encoder;
    private readonly CalcBasedBattleDecisionService _fallback;
    private readonly GladionActionGuard _guard;
    private readonly GladionTurnSearch _search;
    private readonly IBattleTelemetryService _telemetryService;
    private readonly GladionModelOptions _options;
    private readonly GladionValueCalibration _calibration;

    public GladionBattleDecisionService(IGladionModel model,
        IGladionEncoder encoder,
        CalcBasedBattleDecisionService fallback,
        GladionActionGuard guard,
        GladionTurnSearch search,
        IBattleTelemetryService telemetryService,
        GladionModelOptions options)
    {
        _model = model;
        _encoder = encoder;
        _fallback = fallback;
        _guard = guard;
        _search = search;
        _telemetryService = telemetryService;
        _options = options;
        _calibration = GladionValueCalibration.Load(options.ValueCalibrationPath);
    }

    /// <summary>
    /// The strategy this model version plays as.
    /// </summary>
    public BattleDecisionStrategy Strategy => _options.Strategy;

    /// <summary>
    /// Whether it can be chosen as a search variant: Showdown's simulator is available (and the engine, for a deep
    /// search variant). A deep search variant whose engine turns itself off while it plays goes on with the one-turn
    /// search, not with the model alone.
    /// </summary>
    public bool CanSearch => _options.Search && (_options.DeepSearch ? _search.IsDeepAvailable : _search.IsAvailable);

    /// <summary>
    /// How well its search works right now.
    /// </summary>
    public BattleSearchStatus SearchStatus
    {
        get
        {
            if (!_options.Search)
            {
                return BattleSearchStatus.NotUsed;
            }

            if (!_search.IsAvailable)
            {
                return BattleSearchStatus.Off;
            }

            return CanSearch ? BattleSearchStatus.Working : BattleSearchStatus.DeepSearchOff;
        }
    }

    public async Task<BattleDecision> GetDecisionAsync(BattleContext context,
        CancellationToken cancellationToken = default)
    {
        if (context.IsBattleOver || context.Wait)
        {
            return null;
        }

        using var activity = _telemetryService.StartDecision(Strategy, context);
        var stopwatch = Stopwatch.StartNew();
        var (decision, source) = await DecideAsync(context, cancellationToken);
        activity?.SetTag("source", source.ToString());
        if (source is BattleDecisionSource.SearchFailed or BattleDecisionSource.SearchUnavailable)
        {
            activity?.SetStatus(ActivityStatusCode.Error, "played without its search");
        }

        if (decision != null)
        {
            _telemetryService.RecordDecision(Strategy, source, stopwatch.Elapsed);
        }

        return decision;
    }

    private async Task<(BattleDecision Decision, BattleDecisionSource Source)> DecideAsync(BattleContext context,
        CancellationToken cancellationToken)
    {
        if (!_model.IsLoaded || context.TeamPreview || context.ActiveSlots.Count > 1)
        {
            return await FallBackAsync(context, cancellationToken);
        }

        BattleObservation observation;
        float[] logits;
        float value;
        try
        {
            observation = _encoder.Encode(context);
            if (observation == null || !observation.Mask.Any(legal => legal))
            {
                return await FallBackAsync(context, cancellationToken);
            }

            (logits, value) = _model.Evaluate(observation);
        }
        catch (Exception exception)
        {
            // Never leave a battle without a choice: the timer would forfeit it
            Log.Warning(exception, "{Strategy} failed in {Room}; using fallback", Strategy, context.RoomId);
            return await FallBackAsync(context, cancellationToken);
        }

        var allowed = Allowed(ArgMax(logits, observation.Mask), observation, context);
        var action = ArgMax(logits, allowed);
        (action, var source) = await SearchAsync(action, logits, allowed, observation, context, cancellationToken);
        var decision = ToDecision(action, observation);

        if (decision == null)
        {
            Log.Warning("{Strategy} action {Action} could not be mapped in {Room}; using fallback", Strategy, action,
                context.RoomId);
            return await FallBackAsync(context, cancellationToken);
        }

        Log.Debug("{Strategy} decision in {Room}: action {Action}, value {Value:F2} (expected return {Expected:F2})",
            Strategy, context.RoomId, action, value, _calibration.Apply(value));
        return (decision, source);
    }

    private async Task<(BattleDecision Decision, BattleDecisionSource Source)> FallBackAsync(BattleContext context,
        CancellationToken cancellationToken) =>
        (await _fallback.GetDecisionAsync(context, cancellationToken), BattleDecisionSource.DamageCalc);

    /// <summary>
    /// The legal actions the guard doesn't veto (all the legal ones when it would veto them all, or fails).
    /// <paramref name="action"/>, the model's choice, is logged when it is vetoed.
    /// </summary>
    private bool[] Allowed(int action, BattleObservation observation, BattleContext context)
    {
        IReadOnlyDictionary<int, string> vetoes;
        try
        {
            vetoes = _guard.GetVetoes(context, observation);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "{Strategy} guard failed in {Room}; playing the model's action", Strategy,
                context.RoomId);
            return observation.Mask;
        }

        var allowed = observation.Mask.Select((legal, index) => legal && !vetoes.ContainsKey(index)).ToArray();
        if (!allowed.Any(legal => legal))
        {
            return observation.Mask;
        }

        if (action >= 0 && vetoes.TryGetValue(action, out var reason))
        {
            Log.Information("{Strategy} guard in {Room}: action {Action} vetoed ({Reason})", Strategy,
                context.RoomId, action, reason);
        }

        return allowed;
    }

    /// <summary>
    /// The action the one-turn search finds best among the allowed ones, or <paramref name="action"/> without a
    /// simulator, when there is nothing to search, or when the search fails or runs out of time; and which it was.
    /// </summary>
    private async Task<(int Action, BattleDecisionSource Source)> SearchAsync(int action, float[] logits,
        bool[] allowed, BattleObservation observation, BattleContext context, CancellationToken cancellationToken)
    {
        if (!_options.Search)
        {
            return (action, BattleDecisionSource.Model);
        }

        // Not CanSearch: without the engine, the deep search is the one-turn search
        if (!_search.IsAvailable)
        {
            return (action, BattleDecisionSource.SearchUnavailable);
        }

        if (action < 0)
        {
            return (action, BattleDecisionSource.NothingToSearch);
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_search.Timeout);
            var report = await _search.SearchAsync(context, logits, allowed, observation, (_model, _encoder),
                _options.DeepSearch, timeout.Token);
            if (report?.Choice is not { } found)
            {
                return (action, BattleDecisionSource.NothingToSearch);
            }

            if (found != action)
            {
                Log.Debug("{Strategy} search in {Room}: action {Action} -> {Searched}", Strategy, context.RoomId,
                    action, found);
            }

            return (found, SourceOf(report));
        }
        catch (Exception exception) when (exception is not OperationCanceledException ||
                                          !cancellationToken.IsCancellationRequested)
        {
            Log.Warning(exception, "{Strategy} search failed in {Room}; playing the model's action", Strategy,
                context.RoomId);
            return (action, BattleDecisionSource.SearchFailed);
        }
    }

    private BattleDecisionSource SourceOf(TurnSearchReport report)
    {
        if (!_options.DeepSearch)
        {
            return BattleDecisionSource.OneTurnSearch;
        }

        return report.Deep?.Choice == null ? BattleDecisionSource.DeepSearchFallback : BattleDecisionSource.DeepSearch;
    }

    private static BattleDecision ToDecision(int action, BattleObservation observation)
    {
        if (action < 0)
        {
            return null;
        }

        if (action < FirstMoveAction)
        {
            // Model slot -> current request order (Showdown reorders the team after each switch).
            var sideIndex = observation.TeamSlotToSideIndex[action];
            return sideIndex < 0 ? null : new BattleDecision(BattleDecisionType.Switch, [sideIndex + 1]);
        }

        // Model move -> position in the request's moves, which can differ (locked moves, Struggle, recharge).
        var moveIndex = (action - FirstMoveAction) % BattleObservation.MoveCount;
        var requestIndex = observation.MoveSlotToRequestIndex[moveIndex];
        var terastallize = action >= FirstTeraAction;
        return requestIndex < 0
            ? null
            : new BattleDecision(BattleDecisionType.Move, [requestIndex + 1], terastallize);
    }

    private static int ArgMax(float[] logits, bool[] mask)
    {
        var best = -1;
        for (var i = 0; i < logits.Length; i++)
        {
            if (mask[i] && (best < 0 || logits[i] > logits[best]))
            {
                best = i;
            }
        }

        return best;
    }
}
