namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// A decision's search in full: what each candidate scored, not only the action played.
/// </summary>
/// <param name="Candidates">The model's actions searched (0-13), in the order of <paramref name="OneTurn"/>'s rows.
/// </param>
/// <param name="OneTurn">The one-turn search.</param>
/// <param name="Deep">The deep search on top of it, null when it wasn't asked for or the engine isn't available.</param>
/// <param name="Choice">The action played: the deep search's choice, else the one-turn search's; null when neither
/// chose.</param>
public sealed record TurnSearchReport(
    IReadOnlyList<int> Candidates,
    OneTurnResult OneTurn,
    DeepSearchResult Deep,
    int? Choice);
