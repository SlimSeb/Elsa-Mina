namespace ElsaMina.Battles.Strategies.Gladion;

/// <summary>
/// One exported Gladion model version: export_onnx.py writes gladion.onnx and encoder_spec.json into
/// <paramref name="ModelDirectory"/>.
/// </summary>
/// <param name="Strategy">The battle strategy that plays with this model.</param>
/// <param name="ModelDirectory">The directory holding gladion.onnx and encoder_spec.json.</param>
/// <param name="Search">Whether the strategy searches one turn ahead (a model's search variant).</param>
/// <param name="DeepSearch">Whether it adds poke-engine's MCTS to that search (a model's deep search variant).</param>
public sealed record GladionModelOptions(
    BattleDecisionStrategy Strategy,
    string ModelDirectory,
    bool Search = false,
    bool DeepSearch = false)
{
    public string ModelPath => Path.Join(ModelDirectory, "gladion.onnx");
    public string EncoderSpecPath => Path.Join(ModelDirectory, "encoder_spec.json");
    public string ValueCalibrationPath => Path.Join(ModelDirectory, "value_calibration.json");
}
