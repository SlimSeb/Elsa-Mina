namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// The three exported networks. Batches are flattened, one team after the other.
/// </summary>
public interface ITeamNetworks
{
    /// <summary>
    /// [count, 48] tokens to [count, 48, vocabulary] logits: what each hidden field could be.
    /// </summary>
    float[] Complete(long[] tokens, int count, long month, long rating);

    /// <summary>
    /// [count, 48] tokens to one vector per team, flattened, for <see cref="Compare"/>.
    /// </summary>
    float[] EncodeTeams(long[] tokens, int count);

    /// <summary>
    /// The probability that each team of <paramref name="ones"/> beats the one at the same place in
    /// <paramref name="twos"/>, at equal ratings.
    /// </summary>
    double[] Compare(float[] ones, float[] twos, int count);
}
