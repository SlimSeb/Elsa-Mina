using System.Text.Json.Nodes;
using ElsaMina.Battles.Strategies.GladionObservationV2;
using ElsaMina.Battles.Tracking;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// The Encore and Disable on each side's active Pokémon, read from the battle's lines (tools/gladion/search.py's
/// move_locks) as search_sim.js writes them onto the simulated Pokémon: {"id": "encore" / "disable", "move": the
/// locked or disabled move, "turns": the end-of-turns left before it wears off}. The tracker knows a Pokémon is
/// encored, not into which move nor for how long.
/// <list type="bullet">
/// <item>Encore locks the Pokémon into its last move for 3 turns, the current one included, or 4 when it had already
/// moved that turn (Showdown's encore condition).</item>
/// <item>Disable names its move and lasts 4 turns, the current one included, or 5 when the Pokémon had already moved
/// that turn; Cursed Body's (on the attacker, as it moves) lasts 4.</item>
/// <item>Both end with their |-end| line, or when the Pokémon leaves the field.</item>
/// </list>
/// </summary>
public static class MoveLocks
{
    public const string ENCORE = "encore";
    public const string DISABLE = "disable";
    private const int ENCORE_TURNS = 3;
    private const int DISABLE_TURNS = 4;
    private const string MOVE_PREFIX = "move: ";
    private const string LOCKED_MOVE_TAG = "[from]lockedmove";
    private const string FROM_ABILITY_TAG = "[from] ability:";
    private static readonly HashSet<string> LEAVES = ["switch", "drag", "faint"];

    /// <summary>
    /// The volatiles of each side's active Pokémon ("p1" / "p2"), as search_sim.js reads them.
    /// </summary>
    public static Dictionary<string, JsonArray> Read(IEnumerable<string[]> lines)
    {
        var sides = new Dictionary<string, SideLocks> { ["p1"] = new(), ["p2"] = new() };
        foreach (var line in lines)
        {
            if (line.Length < 2)
            {
                continue;
            }

            if (line[1] == "turn")
            {
                foreach (var side in sides.Values)
                {
                    side.EndTurn();
                }

                continue;
            }

            if (line.Length < 3 || !sides.TryGetValue(ProtocolHistory.SideAndName(line[2]).Side, out var locks))
            {
                continue;
            }

            Apply(locks, line);
        }

        return sides.ToDictionary(pair => pair.Key, pair => pair.Value.ToJson());
    }

    private static void Apply(SideLocks locks, string[] line)
    {
        var kind = line[1];
        if (LEAVES.Contains(kind))
        {
            locks.Leave();
        }
        else if (kind == "move")
        {
            if (ProtocolHistory.IsChosenMove(line) || line.Skip(4).Contains(LOCKED_MOVE_TAG))
            {
                locks.LastMove = ShowdownId.ToId(line[3]);
            }

            locks.MovedThisTurn = true;
        }
        else if (kind == "cant")
        {
            locks.MovedThisTurn = true;
        }
        else if (kind == "-start" && line.Length > 3)
        {
            var effect = ShowdownId.ToId(line[3].Replace(MOVE_PREFIX, ""));
            if (effect == ENCORE && locks.LastMove != null)
            {
                locks.Start(ENCORE, locks.LastMove, ENCORE_TURNS + (locks.MovedThisTurn ? 1 : 0));
            }
            else if (effect == DISABLE && line.Length > 4)
            {
                var fromAbility = line.Skip(5).Any(part => part.StartsWith(FROM_ABILITY_TAG, StringComparison.Ordinal));
                locks.Start(DISABLE, ShowdownId.ToId(line[4]),
                    DISABLE_TURNS + (locks.MovedThisTurn && !fromAbility ? 1 : 0));
            }
        }
        else if (kind == "-end" && line.Length > 3)
        {
            locks.End(ShowdownId.ToId(line[3].Replace(MOVE_PREFIX, "")));
        }
    }
}
