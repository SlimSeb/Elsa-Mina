namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// The deep search's arithmetic, per candidate (tools/gladion/deep_search.py's deep_scores, tied, and combine and
/// deep_mix in "tiebreak" mode): keep the two in step.
/// </summary>
public static class DeepSearchScores
{
    /// <summary>
    /// Each candidate's deep score: its MCTS mean score mapped to the value's [-1, 1] (2 x mean - 1), averaged over the
    /// states that searched it (NaN when none did); each candidate's share of the root visits, averaged over the states
    /// searched; and how many were. A state without one row per candidate, or without any visit, is left out.
    /// </summary>
    public static (double[] Scores, double[] Shares, int Searched) Score(IReadOnlyList<MctsStateResult> results,
        int candidates)
    {
        var sums = new double[candidates];
        var counts = new int[candidates];
        var shares = new double[candidates];
        var searched = 0;
        foreach (var rows in results.Select(result => result?.Candidates))
        {
            if (rows == null || rows.Count != candidates)
            {
                continue;
            }

            var visits = rows.Sum(row => row?.Visits ?? 0);
            if (visits <= 0)
            {
                continue;
            }

            searched++;
            for (var i = 0; i < candidates; i++)
            {
                if (rows[i] is not { Visits: > 0 } row)
                {
                    continue;
                }

                shares[i] += (double)row.Visits / visits;
                sums[i] += 2 * row.Score - 1;
                counts[i]++;
            }
        }

        var scores = Enumerable.Range(0, candidates)
            .Select(i => counts[i] > 0 ? sums[i] / counts[i] : double.NaN)
            .ToArray();
        return (scores, shares.Select(share => share / Math.Max(searched, 1)).ToArray(), searched);
    }

    /// <summary>
    /// The candidates within <paramref name="margin"/> of the best deep score (none without a deep score).
    /// </summary>
    public static bool[] Tied(IReadOnlyList<double> deep, double margin)
    {
        var finite = deep.Where(double.IsFinite).ToList();
        if (finite.Count == 0)
        {
            return new bool[deep.Count];
        }

        var best = finite.Max();
        return deep.Select(score => double.IsFinite(score) && score >= best - margin).ToArray();
    }

    /// <summary>
    /// Each candidate's score in "tiebreak" mode (the highest is played; NaN: not a choice): MCTS decides, the
    /// candidates tied for the best deep score keep their one-turn score (<paramref name="shallow"/>, with its prior
    /// bonus), the others are out. A tied candidate without a one-turn score keeps one below every other's, ranked by
    /// its deep score.
    /// </summary>
    public static double[] Tiebreak(IReadOnlyList<double> deep, IReadOnlyList<double> shallow, double margin)
    {
        var ties = Tied(deep, margin);
        if (!ties.Contains(true))
        {
            return deep.Select(_ => double.NaN).ToArray();
        }

        var finiteShallow = shallow.Where(double.IsFinite).ToList();
        var floor = finiteShallow.Count > 0 ? finiteShallow.Min() - 1 : 0;
        var bestDeep = deep.Where(double.IsFinite).Max();
        return Enumerable.Range(0, deep.Count).Select(TieScore).ToArray();

        double TieScore(int candidate)
        {
            if (!ties[candidate])
            {
                return double.NaN;
            }

            return double.IsFinite(shallow[candidate]) ? shallow[candidate] : floor + deep[candidate] - bestDeep;
        }
    }

    /// <summary>
    /// What we draw from without the opponent's history in "tiebreak" mode: the one-turn equilibrium mix
    /// (<paramref name="shallowMix"/>) over the tied candidates, normalized; their visit shares when that mix gives them
    /// nothing.
    /// </summary>
    public static double[] Mix(IReadOnlyList<double> deep, IReadOnlyList<double> shares,
        IReadOnlyList<double> shallowMix, double margin)
    {
        var ties = Tied(deep, margin);
        var mix = ties.Select((tie, i) => tie ? shallowMix[i] : 0).ToArray();
        if (mix.Sum() <= 0)
        {
            mix = ties.Select((tie, i) => tie ? shares[i] : 0).ToArray();
        }

        var total = mix.Sum();
        return total > 0 ? mix.Select(weight => weight / total).ToArray() : mix;
    }
}
