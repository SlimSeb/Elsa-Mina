using ElsaMina.Commands.TeamBuilding.Data;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// What goes together in a set: the rules of tools/teambuilder/baseline.py (fits_item, _fits_moves).
/// </summary>
public static class SetRules
{
    public static readonly string[] STATS = ["hp", "atk", "def", "spa", "spd", "spe"];

    private const string STATUS = "Status";
    private const int INVESTED = 100;
    private static readonly HashSet<string> ITEM_SWAPS = ["trick", "switcheroo"];

    /// <summary>
    /// No status move on Assault Vest or on a Choice item (item swaps aside), no special move on Choice Band, no physical
    /// one on Choice Specs.
    /// </summary>
    public static bool FitsItem(TeamBuilderData data, string moveId, string itemId)
    {
        if (itemId == null || !data.Moves.TryGetValue(moveId, out var move) ||
            !data.Items.TryGetValue(itemId, out var item))
        {
            return true;
        }

        if (itemId == "assaultvest")
        {
            return move.Category != STATUS;
        }

        if (!item.IsChoice)
        {
            return true;
        }

        return move.Category switch
        {
            STATUS => ITEM_SWAPS.Contains(moveId),
            "Special" => itemId != "choiceband",
            _ => itemId != "choicespecs"
        };
    }

    /// <summary>
    /// The nature and EVs don't lower an attacking stat the moves use, nor raise one they don't.
    /// </summary>
    public static bool FitsMoves(TeamBuilderData data, string nature, int[] effortValues, IEnumerable<string> moves)
    {
        var natureInfo = data.Natures[nature.ToLowerInvariant()];
        var used = moves.Select(move => data.Moves.GetValueOrDefault(move)?.AttackStat).ToHashSet();
        return FitsStat("atk") && FitsStat("spa");

        bool FitsStat(string stat) => used.Contains(stat)
            ? natureInfo.Minus != stat
            : natureInfo.Plus != stat && effortValues[Array.IndexOf(STATS, stat)] < INVESTED;
    }
}
