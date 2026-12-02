using ElsaMina.Battles.Strategies.GladionObservationV2;
using ElsaMina.Battles.Tracking;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// What the opponent chose at its earlier turns that began with the same two Pokémon facing each other as the last
/// one (tools/gladion/search.py's opponent_history), labeled the way search_sim.js labels the opponent's actions: a
/// move by id ("+tera" when it terastallized that turn), a switch by the name of the Pokémon it brought in.
/// <list type="bullet">
/// <item>A switch is a choice when it comes before any |move|, |cant| or |faint| of the turn: a U-turn's, a
/// replacement's after a faint, an Eject Button's or a dragged-in Pokémon's is not.</item>
/// <item>A move is its first |move| of the turn, unless locked into or called ("[from]"): then, like a |cant| or its
/// Pokémon fainting first, the turn tells nothing.</item>
/// </list>
/// </summary>
public static class OpponentHistory
{
    public const string TERA_SUFFIX = "+tera";
    private static readonly HashSet<string> ENTRANCES = ["switch", "drag", "replace"];
    private static readonly HashSet<string> RESOLVED = ["move", "cant", "faint"];

    /// <summary>
    /// How many times the opponent chose each action in the current matchup (both sides' active Pokémon as of the
    /// last |turn| line), from the battle's lines and our side ("p1" / "p2").
    /// </summary>
    public static Dictionary<string, int> InCurrentMatchup(IEnumerable<string[]> lines, string ours)
    {
        if (ours == null)
        {
            return [];
        }

        var theirs = ProtocolHistory.OpponentRole(ours);
        var active = new Dictionary<string, string> { [ours] = null, [theirs] = null };
        var choices = new Dictionary<(string Ours, string Theirs), Dictionary<string, int>>();
        (string Ours, string Theirs) matchup = (null, null);
        var open = false;      // the opponent's choice of this turn is still to be read
        var resolved = false;  // a move, |cant| or faint happened this turn: switches are no choice any more
        var tera = false;
        foreach (var line in lines)
        {
            if (line.Length < 2)
            {
                continue;
            }

            var kind = line[1];
            if (kind == "turn")
            {
                matchup = (active[ours], active[theirs]);
                open = matchup.Ours != null && matchup.Theirs != null;
                resolved = false;
                tera = false;
                continue;
            }

            if (line.Length < 3)
            {
                continue;
            }

            var (side, name) = ProtocolHistory.SideAndName(line[2]);
            if (kind == "-terastallize" && side == theirs)
            {
                tera = true;
            }
            else if (ENTRANCES.Contains(kind))
            {
                if (open && !resolved && kind == "switch" && side == theirs)
                {
                    Count(choices, matchup, name);
                    open = false;
                }

                if (active.ContainsKey(side))
                {
                    active[side] = name;
                }
            }
            else if (RESOLVED.Contains(kind))
            {
                if (open && side == theirs)
                {
                    if (ProtocolHistory.IsChosenMove(line))
                    {
                        Count(choices, matchup, ShowdownId.ToId(line[3]) + (tera ? TERA_SUFFIX : ""));
                    }

                    open = false;
                }

                resolved = true;
            }
        }

        return choices.GetValueOrDefault((active[ours], active[theirs])) ?? [];
    }

    private static void Count(Dictionary<(string Ours, string Theirs), Dictionary<string, int>> choices,
        (string Ours, string Theirs) matchup, string label)
    {
        if (!choices.TryGetValue(matchup, out var counts))
        {
            counts = [];
            choices[matchup] = counts;
        }

        counts[label] = counts.GetValueOrDefault(label) + 1;
    }
}
