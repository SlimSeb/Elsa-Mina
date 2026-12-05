namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// How much the Gladion search looks at (tools/gladion/search.py's SearchConfig, the settings it was measured with).
/// </summary>
public sealed record GladionSearchOptions
{
    /// <summary>What a state's search is given when counting iterations instead of time.</summary>
    private static readonly TimeSpan ITERATIONS_ROUND = TimeSpan.FromSeconds(1);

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

    // The deep search (the "+deep" strategies, GladionDeepSearch): poke-engine's MCTS on the candidates, the one-turn
    // search breaking ties. search.py's mcts_* settings, combine "tiebreak" (the measured winner: blend is Python only)

    /// <summary>Guesses of the opponent's sets the engine searches (the first ones are the one-turn search's).</summary>
    public int MctsDeterminizations { get; init; } = 4;

    /// <summary>
    /// How long the engine searches each guess: 1 s on the bot, about half a turn deeper than the 500 ms search.py
    /// measured. The tree takes about 200 MB per second of search: the production host's memory caps it.
    /// </summary>
    public int MctsMilliseconds { get; init; } = 1000;

    /// <summary>When positive, an exact count of iterations per guess instead of <see cref="MctsMilliseconds"/>.</summary>
    public int MctsIterations { get; init; }

    /// <summary>Guesses searched at once (each on its own thread): the bot's host has one core.</summary>
    public int MctsThreads { get; init; } = 1;

    /// <summary>
    /// How long the engine searches a decision's guesses, <see cref="MctsThreads"/> at a time (a second per guess when
    /// <see cref="MctsIterations"/> counts iterations instead).
    /// </summary>
    public TimeSpan MctsBudget
    {
        get
        {
            var threads = Math.Max(1, MctsThreads);
            var rounds = (MctsDeterminizations + threads - 1) / threads;
            var round = MctsIterations > 0 ? ITERATIONS_ROUND : TimeSpan.FromMilliseconds(MctsMilliseconds);
            return round * rounds;
        }
    }

    /// <summary>
    /// The evaluation points a side loses once it has terastallized (poke-engine's evaluation: 75). 0: when to tera is
    /// the model's call, its candidates come from its policy.
    /// </summary>
    public double MctsTeraPenalty { get; init; }

    /// <summary>
    /// Candidates whose deep score (on the value's [-1, 1] scale) is within this of the best are tied: the one-turn
    /// search's score decides between them.
    /// </summary>
    public double TieMargin { get; init; } = 0.02;

    /// <summary>
    /// Past this, the decision is the model's own. It must hold the one-turn search (0.5 to 1.5 s), the deep search's
    /// budget (<see cref="MctsBudget"/>) and 1 s of margin, or the deep search falls back to the one-turn search on
    /// every turn.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(10);
}
