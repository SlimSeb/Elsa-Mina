namespace ElsaMina.BattleAssistant;

/// <summary>
/// A model's logits read as a policy.
/// </summary>
public static class PolicyMath
{
    /// <summary>
    /// The probabilities of the <paramref name="mask"/>'s actions, 0 for the others.
    /// </summary>
    public static double[] Softmax(float[] logits, bool[] mask)
    {
        var probabilities = new double[logits.Length];
        var max = double.NegativeInfinity;
        for (var i = 0; i < logits.Length; i++)
        {
            if (mask[i])
            {
                max = Math.Max(max, logits[i]);
            }
        }

        var sum = 0.0;
        for (var i = 0; i < logits.Length; i++)
        {
            probabilities[i] = mask[i] ? Math.Exp(logits[i] - max) : 0;
            sum += probabilities[i];
        }

        for (var i = 0; i < logits.Length && sum > 0; i++)
        {
            probabilities[i] /= sum;
        }

        return probabilities;
    }

    /// <summary>
    /// The most likely of the <paramref name="candidates"/>, null when there is none.
    /// </summary>
    public static int? Best(float[] logits, bool[] candidates)
    {
        int? best = null;
        for (var i = 0; i < logits.Length; i++)
        {
            if (candidates[i] && (best == null || logits[i] > logits[best.Value]))
            {
                best = i;
            }
        }

        return best;
    }
}
