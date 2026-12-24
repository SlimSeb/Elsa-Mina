using System.Diagnostics;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.LanguageModel.Google;
using ElsaMina.Core.Services.LanguageModel.Mistral;
using ElsaMina.Core.Services.LanguageModel.OpenAi;
using ElsaMina.Core.Services.LanguageModel.ZAi;
using ElsaMina.Core.Services.Telemetry;
using ElsaMina.Logging;

namespace ElsaMina.Core.Services.LanguageModel;

/// <summary>
/// Attempts multiple language model providers in a fixed order until one succeeds.
/// </summary>
public class LanguageModelResolver : ILanguageModelProvider
{
    private readonly IConfiguration _configuration;
    private readonly Lazy<GeminiFlashProvider> _geminiProvider;
    private readonly Lazy<GlmFlashProvider> _glmProvider;
    private readonly Lazy<MistralSmallProvider> _mistralProvider;
    private readonly Lazy<GptMiniProvider> _gptProvider;
    private readonly ITelemetryService _telemetryService;
    private List<ILanguageModelProvider> _cachedProviders;

    // Lazy : un provider est construit que si sa clé d'API est configurée
    public LanguageModelResolver(IConfiguration configuration,
        Lazy<GeminiFlashProvider> geminiProvider,
        Lazy<GlmFlashProvider> glmProvider,
        Lazy<MistralSmallProvider> mistralProvider,
        Lazy<GptMiniProvider> gptProvider,
        ITelemetryService telemetryService)
    {
        _configuration = configuration;
        _geminiProvider = geminiProvider;
        _glmProvider = glmProvider;
        _mistralProvider = mistralProvider;
        _gptProvider = gptProvider;
        _telemetryService = telemetryService;
    }

    /// <summary>
    /// Sends a single prompt and falls back to other providers if the call fails.
    /// </summary>
    public Task<string> AskLanguageModelAsync(string prompt, CancellationToken cancellationToken = default)
    {
        return ExecuteWithFallbackAsync(provider =>
        {
            Log.Information("Sending prompt to language model provider {Prompt}", prompt);
            return provider.AskLanguageModelAsync(prompt, cancellationToken);
        });
    }

    /// <summary>
    /// Sends a full conversation request and falls back to other providers if the call fails.
    /// </summary>
    public Task<string> AskLanguageModelAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        return ExecuteWithFallbackAsync(provider =>
        {
            Log.Information("Sending request to language model provider {Request}", request);
            return provider.AskLanguageModelAsync(request, cancellationToken);
        });
    }

    /// <summary>
    /// Sends a request with tools and falls back to other providers if the call fails.
    /// </summary>
    public Task<LanguageModelResponse> AskWithToolsAsync(LanguageModelRequest request,
        CancellationToken cancellationToken = default)
    {
        return ExecuteWithFallbackAsync(provider =>
        {
            Log.Information("Sending request with {Count} tools to language model provider {Request}",
                request.Tools?.Count ?? 0, request);
            return provider.AskWithToolsAsync(request, cancellationToken);
        }, response => response is { IsEmpty: false });
    }

    /// <summary>
    /// Tries each resolved provider in order, returning the first non-empty response.
    /// </summary>
    private Task<string> ExecuteWithFallbackAsync(Func<ILanguageModelProvider, Task<string>> action)
    {
        return ExecuteWithFallbackAsync(action, response => !string.IsNullOrWhiteSpace(response));
    }

    private async Task<TResponse> ExecuteWithFallbackAsync<TResponse>(
        Func<ILanguageModelProvider, Task<TResponse>> action, Func<TResponse, bool> isValid) where TResponse : class
    {
        var providers = _cachedProviders ??= GetProviders();

        if (providers.Count == 0)
        {
            Log.Error("No language model providers are configured with API keys.");
            return null;
        }

        foreach (var provider in providers)
        {
            var providerName = provider.GetType().Name;
            using var activity = _telemetryService.StartActivity("language_model.ask");
            activity?.SetTag("provider", providerName);
            var stopwatch = Stopwatch.StartNew();
            try
            {
                var response = await action(provider);
                var isUsable = isValid(response);
                _telemetryService.RecordLanguageModelRequest(providerName, isUsable ? "ok" : "empty",
                    stopwatch.Elapsed.TotalMilliseconds);
                if (isUsable)
                {
                    return response;
                }

                Log.Warning("Language model provider {0} returned an empty response.", providerName);
                activity?.SetStatus(ActivityStatusCode.Error, "empty response");
            }
            catch (Exception ex)
            {
                Log.Error(ex, "Language model provider {0} failed.", providerName);
                activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
                activity?.AddException(ex);
                _telemetryService.RecordLanguageModelRequest(providerName, "failed",
                    stopwatch.Elapsed.TotalMilliseconds);
            }
        }

        return null;
    }

    private List<ILanguageModelProvider> GetProviders()
    {
        var providers = new List<ILanguageModelProvider>();

        // In order of priority
        if (!string.IsNullOrWhiteSpace(_configuration.GeminiApiKey))
        {
            providers.Add(_geminiProvider.Value);
        }

        if (!string.IsNullOrWhiteSpace(_configuration.ZAiApiKey))
        {
            providers.Add(_glmProvider.Value);
        }

        if (!string.IsNullOrWhiteSpace(_configuration.MistralApiKey))
        {
            providers.Add(_mistralProvider.Value);
        }

        if (!string.IsNullOrWhiteSpace(_configuration.ChatGptApiKey))
        {
            providers.Add(_gptProvider.Value);
        }

        return providers;
    }
}