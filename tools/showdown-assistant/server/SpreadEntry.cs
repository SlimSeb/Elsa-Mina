namespace ElsaMina.BattleAssistant;

/// <summary>
/// What a strategy thinks of one of the choices it looked at.
/// </summary>
/// <param name="Action">The model's action (<see cref="ActionAdvice.Action"/>).</param>
/// <param name="Share">Its share of the strategy's spread: the model's probability, the one-turn search's equilibrium
/// mix (all of it on the best answer when it answers the opponent's earlier choices), the deep search's share of
/// MCTS's visits.</param>
/// <param name="Score">The search's score for it, from about -1 (lost) to +1 (won): the value one turn ahead, or
/// MCTS's many turns ahead. Null for a model, or a candidate no simulated turn scored.</param>
/// <param name="OneTurnScore">The deep search: the one-turn search's score, which breaks MCTS's ties.</param>
public sealed record SpreadEntry(int Action, double Share, double? Score, double? OneTurnScore);
