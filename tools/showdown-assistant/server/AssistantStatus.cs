namespace ElsaMina.BattleAssistant;

/// <summary>
/// The server's health, for the extension's options page and panel.
/// </summary>
/// <param name="Model">The first model's strategy name ("gladionv1.1-22m"): the searches play with it.</param>
/// <param name="Loaded">Whether its ONNX file and encoder spec were found.</param>
/// <param name="Strategies">The strategies the panel offers, and whether each can run.</param>
/// <param name="TrainedFormat">The format the models play well.</param>
public sealed record AssistantStatus(
    string Model,
    bool Loaded,
    IReadOnlyList<StrategyStatus> Strategies,
    string TrainedFormat);
