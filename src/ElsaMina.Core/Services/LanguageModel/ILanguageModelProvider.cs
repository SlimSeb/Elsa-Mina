namespace ElsaMina.Core.Services.LanguageModel;

public interface ILanguageModelProvider
{
    Task<string> AskLanguageModelAsync(string prompt, CancellationToken cancellationToken = default);
    Task<string> AskLanguageModelAsync(LanguageModelRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the conversation with <see cref="LanguageModelRequest.Tools"/>: the model answers with text or asks to
    /// call tools. Null when the call failed or the provider is not configured.
    /// </summary>
    Task<LanguageModelResponse> AskWithToolsAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default);
}
