namespace ElsaMina.BattleAssistant;

/// <summary>
/// A strategy the panel shows as a tab, in the server's order (the first available one is the default tab).
/// </summary>
/// <param name="Name">What the analysis endpoint takes ("gladionv1.1-22m+deep").</param>
/// <param name="Label">The tab's text.</param>
/// <param name="Description">The tab's tooltip.</param>
/// <param name="Kind">How it chooses.</param>
/// <param name="Available">Whether it can run (the simulator, the engine, the model are there).</param>
/// <param name="Message">Why it can't, null when it can.</param>
/// <param name="TimeoutSeconds">How long the server lets a search run before giving up (it grows with
/// --MctsMilliseconds), null for a model alone: the extension waits a little longer for its answer.</param>
public sealed record StrategyStatus(
    string Name,
    string Label,
    string Description,
    StrategyKind Kind,
    bool Available,
    string? Message,
    double? TimeoutSeconds);
