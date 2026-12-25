namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// The folder tools/teambuilder/export_bot.py wrote.
/// </summary>
public sealed record TeamBuilderOptions(string Directory)
{
    public string CompletionPath => Path.Join(Directory, "teambuilder.onnx");
    public string WinEncoderPath => Path.Join(Directory, "teambuilder_win_encoder.onnx");
    public string WinComparisonPath => Path.Join(Directory, "teambuilder_win_compare.onnx");
    public string SpecPath => Path.Join(Directory, "teambuilder_spec.json");
    public string DataPath => Path.Join(Directory, "teambuilder_data.json");
}
