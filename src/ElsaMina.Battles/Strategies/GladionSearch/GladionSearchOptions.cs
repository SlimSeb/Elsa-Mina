namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// How much the Gladion search looks at (tools/gladion/search.py's SearchConfig, the settings it was measured with).
/// </summary>
public sealed record GladionSearchOptions
{
    /// <summary>Our candidate actions, the model's most likely first.</summary>
    public int TopK { get; init; } = 3;

    /// <summary>
    /// ...that the model's policy gives at least this probability (the first one always). 0: a model sure of a bad
    /// move still gets alternatives, which measured better (61.9% vs 57.2% against the model alone).
    /// </summary>
    public double MinProbability { get; init; }

    /// <summary>Guesses of the opponent's sets.</summary>
    public int Determinizations { get; init; } = 2;

    /// <summary>Simulated turns per pair of actions and guess.</summary>
    public int Samples { get; init; } = 1;

    public double Gamma { get; init; } = 0.995;

    /// <summary>The faint reward the models were trained with, added to each simulated turn's value.</summary>
    public double FaintReward { get; init; } = 0.1;

    /// <summary>Weight of the log policy probability added to each candidate's score: it breaks near ties.</summary>
    public double PriorWeight { get; init; } = 0.02;

    public int Iterations { get; init; } = 400;

    /// <summary>
    /// How much the opponent's equilibrium mix weighs against what it chose before in the same matchup
    /// (<see cref="OpponentHistory"/>), in turns: after n such turns, its predicted mix is n / (n + this) its past
    /// choices. <see cref="double.PositiveInfinity"/>: the equilibrium alone.
    /// </summary>
    public double HistoryPseudoCount { get; init; } = 2;

    /// <summary>
    /// Without history in the matchup, play from our own equilibrium mix instead of the best score against the
    /// opponent's, so that the same position doesn't always get the same answer. False: always the best score.
    /// </summary>
    public bool PlayMix { get; init; } = true;

    /// <summary>Candidates weighing less than this in our mix are left out of it.</summary>
    public double MixFloor { get; init; } = 0.1;

    /// <summary>Where the mix is drawn from (seeded in tests).</summary>
    public Random Random { get; init; } = Random.Shared;

    /// <summary>Past this, the decision is the model's own.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(8);
}
