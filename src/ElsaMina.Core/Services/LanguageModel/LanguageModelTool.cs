namespace ElsaMina.Core.Services.LanguageModel;

/// <summary>
/// A tool the model may call: what it does and the JSON Schema of its arguments.
/// </summary>
public sealed record LanguageModelTool(string Name, string Description, string ParametersJsonSchema);
