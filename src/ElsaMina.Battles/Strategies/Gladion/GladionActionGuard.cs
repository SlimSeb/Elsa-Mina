using ElsaMina.Battles.Strategies.GladionObservationV2;
using ElsaMina.Battles.Tracking;
using ElsaMina.Core.Services.Dex;

namespace ElsaMina.Battles.Strategies.Gladion;

/// <summary>
/// Vetoes the actions a Gladion model would waste for sure, read from the battle's lines and the current request
/// (tools/gladion/analyze_replays.py's guard_vetoes applies the same rules to saved battles):
/// <list type="bullet">
/// <item>a move our active Pokémon already used on the opposing active with no effect (|-immune|), while neither
/// of them terastallized since (a few moves whose type or immunity changes during a battle excepted);</item>
/// <item>a move that only heals the user, at full HP;</item>
/// <item>Sleep Talk and Snore while awake;</item>
/// <item>a hazard the opponent's side already has every layer of;</item>
/// <item>a status move that raises the user's stats, when every stat it raises is already at +6 (Calm Mind at +6
/// Sp. Atk and Sp. Def; Charge and Defense Curl excepted, their volatile does more);</item>
/// <item>Take Heart at +6 Sp. Atk and Sp. Def without a status it would cure (asleep or frozen, the status is gone
/// before it moves): it fails;</item>
/// <item>Substitute while ours is up: it fails;</item>
/// <item>Wish while our side's Wish is still pending: it fails (<see cref="PendingWishes"/>);</item>
/// <item>every switch, after Showdown said our active Pokémon is trapped (a trapping ability it doesn't announce),
/// until either side's active Pokémon changes.</item>
/// </list>
/// The decision service plays the best action left; a model that only has vetoed actions keeps its choice.
/// </summary>
public class GladionActionGuard
{
    public const string TRAPPED_ERROR = "[Unavailable choice] Can't switch: The active Pokémon is trapped";
    private const int FIRST_MOVE_ACTION = 6;
    private const int FIRST_TERA_ACTION = 10;
    private const string REST = "rest";
    private const string ASLEEP = "slp";
    private const string COMATOSE = "comatose";
    private const string SELF_TARGET = "self";
    private const string MOVE_PREFIX = "move: ";
    private const string STATUS_CATEGORY = "Status";
    private const int MAX_BOOST = 6;
    private const string TAKE_HEART = "takeheart";
    private const string SUBSTITUTE = "substitute";
    private const string SUBSTITUTE_EFFECT = "SUBSTITUTE";

    // Their type, or what they hit, can change during a battle
    private static readonly HashSet<string> CHANGING_MOVES =
    [
        "terablast", "terastarstorm", "weatherball", "terrainpulse", "revelationdance", "aurawheel", "endeavor",
        "dreameater", "synchronoise"
    ];

    private static readonly Dictionary<string, int> HAZARD_LAYERS = new()
    {
        ["stealthrock"] = 1, ["stickyweb"] = 1, ["spikes"] = 3, ["toxicspikes"] = 2
    };

    private static readonly HashSet<string> SLEEP_MOVES = ["sleeptalk", "snore"];

    // Take Heart raises these in its onHit, not in its data's boosts, and cures these statuses
    private static readonly string[] TAKE_HEART_STATS = ["spa", "spd"];
    private static readonly HashSet<string> CURABLE_STATUSES = ["brn", "par", "psn", "tox"];
    private static readonly HashSet<string> BOOSTING_TARGETS = ["self", "allies"];

    // Boosting moves whose volatile does more than the boosts (Charge's next Electric move, Defense Curl's Rollout)
    private static readonly HashSet<string> BOOSTS_AND_MORE = ["charge", "defensecurl"];
    private static readonly HashSet<string> ENTRANCES = ["switch", "drag", "replace"];
    private static readonly HashSet<string> OUTCOME_END = ["move", "switch", "drag", "replace", "turn", "cant", "upkeep"];

    private readonly IBattleDex _dex;

    public GladionActionGuard(IBattleDex dex)
    {
        _dex = dex;
    }

    /// <summary>
    /// The vetoed actions (0-13) and why.
    /// </summary>
    public IReadOnlyDictionary<int, string> GetVetoes(BattleContext context, BattleObservation observation)
    {
        var ours = context.SideId;
        var lines = context.Lines.Select(line => line.Split('|')).ToList();
        var history = Read(lines, ours);
        var vetoes = new Dictionary<int, string>();
        var active = context.SidePokemon.FirstOrDefault(pokemon => pokemon.IsActive);
        var condition = active?.Condition.Split(' ') ?? [];
        var tracked = context.Tracked.ActivePokemon;
        var state = new GuardActiveState
        {
            AtFullHp = active is { MaxHp: > 0 } && active.CurrentHp == active.MaxHp,
            Asleep = active != null && (condition.Contains(ASLEEP) || ShowdownId.ToId(active.Ability) == COMATOSE),
            CurableStatus = condition.Any(CURABLE_STATUSES.Contains),
            Boosts = tracked?.Boosts,
            HasSubstitute = tracked?.Effects.Contains(SUBSTITUTE_EFFECT) == true,
            WishPending = PendingWishes.Read(lines).ContainsKey(ours ?? "")
        };

        for (var j = 0; j < BattleObservation.MoveCount; j++)
        {
            var move = observation.MoveSlotIds[j];
            var reason = move == null ? null : MoveVeto(move, history, state);
            if (reason != null)
            {
                vetoes[FIRST_MOVE_ACTION + j] = reason;
                vetoes[FIRST_TERA_ACTION + j] = reason;
            }
        }

        var forceSwitch = context.ForceSwitchSlots.FirstOrDefault();
        if (!forceSwitch && history.TrappedErrorLine > history.LastEntranceLine)
        {
            for (var slot = 0; slot < BattleObservation.SlotCount; slot++)
            {
                vetoes[slot] = "trapped";
            }
        }

        return vetoes;
    }

    private string MoveVeto(string move, GuardHistory history, GuardActiveState state)
    {
        if (history.OurActive != null && history.OpponentActive != null && !CHANGING_MOVES.Contains(move) &&
            history.ImmuneLines.TryGetValue((history.OurActive, move, history.OpponentActive), out var line) &&
            line > history.TeraLines.GetValueOrDefault((history.Ours, history.OurActive), -1) &&
            line > history.TeraLines.GetValueOrDefault((history.Opponent, history.OpponentActive), -1))
        {
            return $"no effect on {history.OpponentActive} before";
        }

        if (state.AtFullHp && (move == REST ||
                         (_dex.TryGetMove(move, out var entry) && entry.Heal is { Length: 2 } &&
                          entry.Target == SELF_TARGET)))
        {
            return "heals at full HP";
        }

        if (!state.Asleep && SLEEP_MOVES.Contains(move))
        {
            return "only works asleep";
        }

        if (HAZARD_LAYERS.TryGetValue(move, out var layers) &&
            history.OpponentHazards.GetValueOrDefault(move) >= layers)
        {
            return "hazard already set";
        }

        if (state.Boosts != null && BoostsMaxed(move, state.Boosts))
        {
            return "boosts already maxed";
        }

        if (move == TAKE_HEART && state.Boosts != null && !state.CurableStatus &&
            Array.TrueForAll(TAKE_HEART_STATS, stat => state.Boosts.GetValueOrDefault(stat) >= MAX_BOOST))
        {
            return "nothing to raise or cure";
        }

        if (move == SUBSTITUTE && state.HasSubstitute)
        {
            return "substitute already up";
        }

        if (state.WishPending && move == PendingWishes.WISH)
        {
            return "Wish already pending";
        }

        return null;
    }

    /// <summary>
    /// A status move that raises the user's stats, every one of them already at +6.
    /// </summary>
    private bool BoostsMaxed(string move, IReadOnlyDictionary<string, int> boosts)
    {
        if (BOOSTS_AND_MORE.Contains(move) || !_dex.TryGetMove(move, out var entry) ||
            entry.Category != STATUS_CATEGORY || !BOOSTING_TARGETS.Contains(entry.Target))
        {
            return false;
        }

        var raised = RaisedStats(entry.Boosts).ToList();
        return raised.Count > 0 && raised.TrueForAll(stat => boosts.GetValueOrDefault(stat) >= MAX_BOOST);
    }

    private static IEnumerable<string> RaisedStats(StatBoosts boosts)
    {
        if (boosts == null)
        {
            yield break;
        }

        var byStat = new (string Stat, int Amount)[]
        {
            ("atk", boosts.Atk), ("def", boosts.Def), ("spa", boosts.Spa), ("spd", boosts.Spd), ("spe", boosts.Spe),
            ("accuracy", boosts.Accuracy), ("evasion", boosts.Evasion)
        };
        foreach (var (stat, amount) in byStat)
        {
            if (amount > 0)
            {
                yield return stat;
            }
        }
    }

    private static GuardHistory Read(List<string[]> lines, string ours)
    {
        var history = new GuardHistory(ours, ProtocolHistory.OpponentRole(ours));
        var hazards = new Dictionary<string, Dictionary<string, int>> { [ours] = [], [history.Opponent] = [] };
        (string User, string Move)? pending = null;
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Length < 2)
            {
                continue;
            }

            var kind = line[1];
            if (OUTCOME_END.Contains(kind))
            {
                pending = null;
            }

            var (side, name) = line.Length > 2 ? ProtocolHistory.SideAndName(line[2]) : ("", "");
            if (kind == "-swapsideconditions")
            {
                (hazards[ours], hazards[history.Opponent]) = (hazards[history.Opponent], hazards[ours]);
            }
            else if (line.Length < 3)
            {
                continue;
            }
            else if (ENTRANCES.Contains(kind))
            {
                history.SetActive(side, name);
                history.LastEntranceLine = i;
            }
            else if (kind == "move" && side == ours && ProtocolHistory.IsChosenMove(line))
            {
                pending = (name, ShowdownId.ToId(line[3]));
            }
            else if (kind == "-immune" && pending != null && side == history.Opponent)
            {
                history.ImmuneLines[(pending.Value.User, pending.Value.Move, name)] = i;
            }
            else if (kind == "-terastallize")
            {
                history.TeraLines[(side, name)] = i;
            }
            else if (kind is "-sidestart" or "-sideend" && line.Length > 3 && hazards.TryGetValue(side, out var sideHazards))
            {
                var condition = ShowdownId.ToId(line[3].Replace(MOVE_PREFIX, ""));
                sideHazards[condition] = kind == "-sidestart" ? sideHazards.GetValueOrDefault(condition) + 1 : 0;
            }
            else if (kind == "error" && line[2].StartsWith(TRAPPED_ERROR, StringComparison.Ordinal))
            {
                history.TrappedErrorLine = i;
            }
        }

        history.OpponentHazards = hazards[history.Opponent];
        return history;
    }
}
