namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// How a search turns its candidates' scores or mix into one candidate (search.py's nanargmax and _draw).
/// </summary>
public static class CandidatePicker
{
    /// <summary>
    /// The position of the best score (the first of equal ones), null when none is a number.
    /// </summary>
    public static int? Best(IReadOnlyList<double> scores)
    {
        int? best = null;
        for (var i = 0; i < scores.Count; i++)
        {
            if (!double.IsNaN(scores[i]) && (best == null || scores[i] > scores[best.Value]))
            {
                best = i;
            }
        }

        return best;
    }

    /// <summary>
    /// A position drawn from <paramref name="mix"/>, those weighing less than <paramref name="floor"/> left out; null
    /// when none is left.
    /// </summary>
    public static int? Draw(IReadOnlyList<double> mix, double floor, Random random)
    {
        var kept = Enumerable.Range(0, mix.Count).Where(position => mix[position] >= floor).ToList();
        if (kept.Count == 0)
        {
            return null;
        }

        var draw = random.NextDouble() * kept.Sum(position => mix[position]);
        foreach (var position in kept)
        {
            draw -= mix[position];
            if (draw < 0)
            {
                return position;
            }
        }

        return kept[^1];
    }
}
