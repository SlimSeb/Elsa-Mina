using System.Collections.Concurrent;
using ElsaMina.Battles;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Tracking;
using ElsaMina.Logging;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// Follows the battles the extension forwards the way the bot follows its own (BattleService): every line goes through
/// <see cref="BattleMessageParser"/> into the room's <see cref="BattleContext"/>, and each request the player must
/// answer is encoded and scored by the first model, then checked by the guard, as GladionBattleDecisionService does.
/// Instead of playing the best action, it describes every legal one: its probability, the guard's veto, the button
/// it stands for. The other strategies (the searches, the other models) run on demand, when the panel shows their tab
/// (<see cref="StrategyAnalyzer"/>), so they never block the room.
/// </summary>
public sealed class BattleAdvisor
{
    private const string BATTLE_ROOM_PREFIX = "battle-";
    private const string INIT_LINE = "|init|battle";
    private const string DEINIT_LINE = "|deinit";
    private const string TRAINED_FORMAT = "gen9randombattle";
    private const string MOVE_CHOICE = "move";
    private const string TERASTALLIZE_CHOICE = " terastallize";
    private const string FAINTED = "fainted";
    private const int MAX_SESSIONS = 32;
    private const int SWITCH_ACTIONS = 6;
    private const int FIRST_TERA_ACTION = 10;

    private readonly ConcurrentDictionary<string, BattleSession> _sessions = new(StringComparer.Ordinal);
    private readonly IBattleMessageParser _parser;
    private readonly StrategyCatalog _catalog;
    private readonly StrategyAnalyzer _analyzer;
    private readonly GladionActionGuard _guard;
    private readonly IBattleDex _dex;

    public BattleAdvisor(IBattleMessageParser parser,
        StrategyCatalog catalog,
        StrategyAnalyzer analyzer,
        GladionActionGuard guard,
        IBattleDex dex)
    {
        _parser = parser;
        _catalog = catalog;
        _analyzer = analyzer;
        _guard = guard;
        _dex = dex;
    }

    public AssistantStatus GetStatus() =>
        new(_catalog.Primary.Name, _catalog.Primary.Model.IsLoaded, _catalog.Statuses(), TRAINED_FORMAT);

    public static bool IsBattleRoom(string roomId) =>
        roomId.StartsWith(BATTLE_ROOM_PREFIX, StringComparison.Ordinal);

    /// <summary>
    /// Applies a room's frames in order. The advice is the last decision they asked for, or
    /// <see cref="AdviceStatus.Unchanged"/> when they asked for none.
    /// </summary>
    public BattleAdvice ApplyFrames(string roomId, IEnumerable<string> frames, bool reset)
    {
        if (reset)
        {
            Forget(roomId);
        }

        var session = GetSession(roomId);
        lock (session.Gate)
        {
            BattleAdvice? advice = null;
            foreach (var line in frames.SelectMany(frame => frame.Split('\n')))
            {
                advice = ApplyLine(session, line) ?? advice;
            }

            return advice ?? Describe(session, AdviceStatus.Unchanged);
        }
    }

    public void Forget(string roomId)
    {
        if (_sessions.TryRemove(roomId, out var session))
        {
            session.EndDecision();
        }
    }

    /// <summary>
    /// Runs the strategy <paramref name="strategyName"/> (a tab of the panel) on the request <paramref name="rqid"/>,
    /// the one the room's last advice answered. It stops, <see cref="AnalysisStatus.Stale"/>, once the room moves on
    /// to another decision.
    /// </summary>
    public async Task<StrategyAdvice> AnalyzeAsync(string roomId, int rqid, string? strategyName,
        CancellationToken cancellationToken)
    {
        var stale = new StrategyAdvice
        {
            RoomId = roomId, Rqid = rqid, Strategy = strategyName ?? "", Status = AnalysisStatus.Stale
        };
        if (!_catalog.TryGet(strategyName, out var strategy))
        {
            return stale with { Status = AnalysisStatus.Unavailable, Message = $"No strategy {strategyName}" };
        }

        var status = _catalog.Status(strategy);
        if (!status.Available)
        {
            return stale with { Status = AnalysisStatus.Unavailable, Message = status.Message };
        }

        if (!_sessions.TryGetValue(roomId, out var session))
        {
            return stale;
        }

        PendingDecision? pending;
        List<string> lines;
        CancellationToken decision;
        lock (session.Gate)
        {
            pending = session.Pending;
            if (pending == null || pending.Rqid != rqid)
            {
                return stale;
            }

            lines = session.Context.Lines.Take(pending.LineCount).ToList();
            decision = session.DecisionToken;
        }

        using var analysis = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, decision);
        try
        {
            return await _analyzer.AnalyzeAsync(roomId, strategy, pending, lines, analysis.Token);
        }
        catch (OperationCanceledException) when (decision.IsCancellationRequested &&
                                                 !cancellationToken.IsCancellationRequested)
        {
            // The decision is over: the extension no longer waits for this answer
            return stale;
        }
    }

    private BattleSession GetSession(string roomId)
    {
        var session = _sessions.GetOrAdd(roomId, id => new BattleSession(id));
        session.Touch();
        if (_sessions.Count > MAX_SESSIONS)
        {
            // Rooms closed without a |deinit| (the tab was closed)
            var oldest = _sessions.Values.Where(other => other != session).MinBy(other => other.LastUsed);
            if (oldest != null)
            {
                Forget(oldest.RoomId);
            }
        }

        return session;
    }

    private BattleAdvice? ApplyLine(BattleSession session, string line)
    {
        // Same lines as Bot.HandleReceivedMessageAsync: no blank ones, no ">room" header
        if (string.IsNullOrWhiteSpace(line) || line[0] == '>')
        {
            return null;
        }

        if (line.StartsWith(INIT_LINE, StringComparison.Ordinal))
        {
            session.Reset();
        }
        else if (line == DEINIT_LINE)
        {
            Forget(session.RoomId);
            return Describe(session, AdviceStatus.Closed);
        }
        else
        {
            session.MarkStarted();
        }

        var parts = line.Split('|');
        if (parts.Length < 2)
        {
            return null;
        }

        var context = session.Context;
        context.Lines.Add(line);
        if (!_parser.TryApplyMessage(parts, session.RoomId, context, out var result))
        {
            return null;
        }

        return result.Type switch
        {
            BattleMessageType.BattleEnded => Describe(session, AdviceStatus.Over),
            BattleMessageType.RequestUpdated => Advise(session),
            _ => null
        };
    }

    private BattleAdvice Advise(BattleSession session)
    {
        var context = session.Context;
        session.Pending = null;
        if (context.IsBattleOver)
        {
            return Describe(session, AdviceStatus.Over);
        }

        if (context.Wait)
        {
            return Describe(session, AdviceStatus.Waiting);
        }

        var network = _catalog.Primary;
        var unsupported = context switch
        {
            { TeamPreview: true } => "Team preview: the model does not choose leads",
            { ActiveSlots.Count: > 1 } => "Doubles: the model only plays singles",
            _ when !network.Model.IsLoaded => "The model is not loaded: see the server's log",
            _ => null
        };
        if (unsupported != null)
        {
            return Describe(session, AdviceStatus.Unsupported) with { Message = unsupported };
        }

        BattleObservation? observation;
        float[] logits;
        float value;
        try
        {
            observation = network.Encoder.Encode(context);
            if (observation == null || !observation.Mask.Any(legal => legal))
            {
                return Describe(session, AdviceStatus.Unsupported) with
                {
                    Message = "The model cannot read this position"
                };
            }

            (logits, value) = network.Model.Evaluate(observation);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "The model failed in {Room}", context.RoomId);
            return Describe(session, AdviceStatus.Unsupported) with
            {
                Message = $"The model failed on this position: {exception.Message}"
            };
        }

        var vetoes = GetVetoes(context, observation);
        var probabilities = PolicyMath.Softmax(logits, observation.Mask);
        var actions = Enumerable.Range(0, BattleObservation.ActionCount)
            .Where(action => observation.Mask[action])
            .Select(action => DescribeAction(action, context, observation, probabilities[action],
                vetoes.GetValueOrDefault(action)))
            .OfType<ActionAdvice>()
            .OrderByDescending(action => action.Probability)
            .ToList();

        // The guard's choice among what Showdown's buttons can play; all of them when it would veto them all
        var allowed = new bool[BattleObservation.ActionCount];
        var candidates = actions.Any(action => action.Veto == null)
            ? actions.Where(action => action.Veto == null).ToList()
            : actions;
        foreach (var action in candidates)
        {
            allowed[action.Action] = true;
        }

        int? best = actions.Count == 0 ? null : candidates.MaxBy(action => logits[action.Action])!.Action;
        session.Pending = new PendingDecision(context.Rqid, context.Lines.Count, observation, logits, value, allowed);
        return Describe(session, AdviceStatus.Advice) with { Value = value, Best = best, Actions = actions };
    }

    private BattleAdvice Describe(BattleSession session, AdviceStatus status)
    {
        var context = session.Context;
        return new BattleAdvice
        {
            RoomId = session.RoomId,
            Status = status,
            Rqid = context.Rqid,
            Turn = context.Tracked.Turn,
            Format = context.Format,
            IsTrainedFormat = context.Format == TRAINED_FORMAT,
            Partial = session.IsPartial,
            Strategies = _catalog.Statuses()
        };
    }

    private IReadOnlyDictionary<int, string> GetVetoes(BattleContext context, BattleObservation observation)
    {
        try
        {
            return _guard.GetVetoes(context, observation);
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "The guard failed in {Room}", context.RoomId);
            return new Dictionary<int, string>();
        }
    }

    /// <summary>
    /// The action as the request's buttons offer it, null when it maps to none (the bot then falls back on the
    /// damage calc).
    /// </summary>
    private ActionAdvice? DescribeAction(int action, BattleContext context, BattleObservation observation,
        double probability, string? veto)
    {
        if (action < SWITCH_ACTIONS)
        {
            // Model slot -> current request order, which Showdown changes after each switch
            var sideIndex = observation.TeamSlotToSideIndex[action];
            if (sideIndex < 0 || sideIndex >= context.SidePokemon.Count)
            {
                return null;
            }

            var pokemon = context.SidePokemon[sideIndex];
            return new ActionAdvice(action, ActionKind.Switch, GetName(pokemon), GetHealth(pokemon), null, false,
                null, $"switch {sideIndex + 1}", probability, veto);
        }

        // Model move -> position in the request's moves (they differ when locked into a move, or recharging)
        var requestIndex = observation.MoveSlotToRequestIndex[(action - SWITCH_ACTIONS) % BattleObservation.MoveCount];
        var slot = context.ActiveSlots.FirstOrDefault();
        if (slot == null || requestIndex < 0 || requestIndex >= slot.Moves.Count)
        {
            return null;
        }

        var move = slot.Moves[requestIndex];
        var terastallize = action >= FIRST_TERA_ACTION;
        var type = _dex.TryGetMove(move.Id, out var moveData) ? moveData.Type : null;
        var teraType = terastallize ? GetTeraType(context, slot) : null;
        var detail = move.MaxPp > 0 ? $"{move.Pp}/{move.MaxPp} PP" : "";
        var choice = $"{MOVE_CHOICE} {requestIndex + 1}{(terastallize ? TERASTALLIZE_CHOICE : "")}";
        return new ActionAdvice(action, ActionKind.Move, move.Name, detail, type, terastallize, teraType, choice,
            probability, veto);
    }

    private static string GetName(BattlePokemonState pokemon)
    {
        // "p1: Garchomp": the name its switch button shows
        var separator = pokemon.Ident.IndexOf(": ", StringComparison.Ordinal);
        return separator >= 0 ? pokemon.Ident[(separator + 2)..] : pokemon.Details.Split(',')[0];
    }

    private static string GetHealth(BattlePokemonState pokemon)
    {
        if (pokemon.IsFainted)
        {
            return FAINTED;
        }

        var health = pokemon.MaxHp > 0
            ? $"{Math.Round(100.0 * pokemon.CurrentHp / pokemon.MaxHp)}%"
            : "";
        // "250/301 par": the status after the HP
        var status = pokemon.Condition.Split(' ').Skip(1).FirstOrDefault();
        return string.IsNullOrEmpty(status) ? health : $"{health} {status.ToUpperInvariant()}";
    }

    private static string? GetTeraType(BattleContext context, BattleActiveSlot slot)
    {
        if (!string.IsNullOrEmpty(slot.CanTerastallize))
        {
            return slot.CanTerastallize;
        }

        return context.SidePokemon.FirstOrDefault(pokemon => pokemon.IsActive)?.TeraType;
    }
}
