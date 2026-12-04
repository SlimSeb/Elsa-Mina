using ElsaMina.Battles.Strategies.GladionObservationV2;
using ElsaMina.Battles.Tracking;

namespace ElsaMina.Battles.Strategies.Gladion;

/// <summary>
/// The Wish waiting to heal on each side, read from the battle's lines (tools/gladion/search.py's pending_wishes).
/// Wish heals whoever is in its user's slot by half the user's max HP at the end of the next turn, and fails while
/// one is pending there (Showdown's wish slot condition): <see cref="GladionActionGuard"/> vetoes it then, and the
/// search writes it onto the simulated side.
/// <list type="bullet">
/// <item>A Wish starts with its |move| line (called by another move too), unless a |-fail| of the same side follows
/// it: Wish fails only while another one is pending, which stays.</item>
/// <item>It heals at the end of the turn after the one it was used in: each |upkeep| (the end of a turn's residuals)
/// counts one of its two ends of turn down.</item>
/// </list>
/// </summary>
public static class PendingWishes
{
    public const string WISH = "wish";
    private const int WISH_TURNS = 2;
    private static readonly HashSet<string> OUTCOME_END = ["move", "switch", "drag", "replace", "turn", "cant", "upkeep"];

    /// <summary>
    /// Side ("p1" / "p2") -> the name of the Pokémon whose Wish is pending there and the ends of turn left before it
    /// heals (1 when it was used in an earlier turn, 2 during the turn it was used in). Sides without one are absent.
    /// </summary>
    public static Dictionary<string, (string Wisher, int Turns)> Read(IEnumerable<string[]> lines)
    {
        var wishes = new Dictionary<string, (string Wisher, int Turns)>();
        string startingSide = null;
        (string Wisher, int Turns)? replaced = null;
        foreach (var line in lines)
        {
            if (line.Length < 2)
            {
                continue;
            }

            var kind = line[1];
            if (kind == "-fail" && startingSide != null && line.Length > 2 &&
                ProtocolHistory.SideAndName(line[2]).Side == startingSide)
            {
                Restore(wishes, startingSide, replaced);
                startingSide = null;
                continue;
            }

            if (OUTCOME_END.Contains(kind))
            {
                startingSide = null;
            }

            if (kind == "upkeep")
            {
                EndTurn(wishes);
            }
            else if (kind == "move" && line.Length > 3 && ShowdownId.ToId(line[3]) == WISH)
            {
                var (side, name) = ProtocolHistory.SideAndName(line[2]);
                replaced = wishes.TryGetValue(side, out var pending) ? pending : null;
                wishes[side] = (name, WISH_TURNS);
                startingSide = side;
            }
        }

        return wishes;
    }

    private static void Restore(Dictionary<string, (string Wisher, int Turns)> wishes, string side,
        (string Wisher, int Turns)? replaced)
    {
        if (replaced == null)
        {
            wishes.Remove(side);
        }
        else
        {
            wishes[side] = replaced.Value;
        }
    }

    private static void EndTurn(Dictionary<string, (string Wisher, int Turns)> wishes)
    {
        foreach (var side in wishes.Keys.ToList())
        {
            var (wisher, turns) = wishes[side];
            if (turns <= 1)
            {
                wishes.Remove(side);
            }
            else
            {
                wishes[side] = (wisher, turns - 1);
            }
        }
    }
}
