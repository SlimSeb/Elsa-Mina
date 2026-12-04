namespace ElsaMina.BattleAssistant;

/// <summary>
/// A strategy the panel offers as a tab: a model alone, or the first model with a search on top.
/// </summary>
/// <param name="Name">The bot's name for it ("gladionv1.1-22m+deep"): what the extension asks for.</param>
/// <param name="Kind">How it chooses.</param>
/// <param name="Network">The model it plays with.</param>
/// <param name="Label">The tab's text ("1.1 deep").</param>
/// <param name="Description">What it does, for the tab's tooltip.</param>
public sealed record AdviceStrategy(
    string Name,
    StrategyKind Kind,
    GladionNetwork Network,
    string Label,
    string Description);
