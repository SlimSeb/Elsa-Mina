using ElsaMina.Battles;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// One battle room the extension forwards: its <see cref="BattleContext"/>, the way BattleService keeps one per room.
/// </summary>
public sealed class BattleSession
{
    private bool _hasStarted;
    private PendingDecision? _pending;

    // One source per decision. Without a timer it holds nothing to release: a cancelled one is simply dropped, so a
    // search that just read its token never meets a disposed source
    private CancellationTokenSource _decision = new();

    public BattleSession(string roomId)
    {
        RoomId = roomId;
        Context = new BattleContext(roomId);
    }

    public string RoomId { get; }

    /// <summary>Held while lines are applied or read: one request at a time per room.</summary>
    public Lock Gate { get; } = new();

    public BattleContext Context { get; private set; }

    /// <summary>The decision the room waits for, null when there is none. Replacing it ends the previous one.</summary>
    public PendingDecision? Pending
    {
        get => _pending;
        set
        {
            if (_pending != null && !ReferenceEquals(_pending, value))
            {
                EndDecision();
            }

            _pending = value;
        }
    }

    /// <summary>
    /// Cancelled once the decision is over (the next request came, the room started over or closed): the searches
    /// still running on it stop, rather than hold the engine, and its memory, into the next turn.
    /// </summary>
    public CancellationToken DecisionToken => _decision.Token;

    /// <summary>Whether the room's first line was not its |init|battle (the server joined mid-battle).</summary>
    public bool IsPartial { get; private set; }

    /// <summary>When a request last touched the room (<see cref="Environment.TickCount64"/>).</summary>
    public long LastUsed { get; private set; } = Environment.TickCount64;

    /// <summary>
    /// The room starts over: its |init|battle came (a new battle, or Showdown sending the log again on reconnect).
    /// </summary>
    public void Reset()
    {
        Context = new BattleContext(RoomId);
        Pending = null;
        _hasStarted = true;
        IsPartial = false;
    }

    /// <summary>
    /// A line other than |init|battle came: the first one makes the room partial.
    /// </summary>
    public void MarkStarted()
    {
        if (!_hasStarted)
        {
            _hasStarted = true;
            IsPartial = true;
        }
    }

    public void Touch() => LastUsed = Environment.TickCount64;

    /// <summary>Stops the searches running on the current decision.</summary>
    public void EndDecision() => Interlocked.Exchange(ref _decision, new CancellationTokenSource()).Cancel();
}
