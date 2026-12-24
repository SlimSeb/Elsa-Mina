using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.FeatureSwitches;
using ElsaMina.Core.Services.LanguageModel;
using ElsaMina.Core.Services.Telemetry;
using ElsaMina.Logging;

namespace ElsaMina.Core.Services.BotActions;

public class BotActionRunner : IBotActionRunner
{
    private static readonly TimeSpan CONFIRMATION_DELAY = TimeSpan.FromMinutes(2);

    private readonly IReadOnlyDictionary<string, IBotAction> _actionsByName;
    private readonly IFeatureSwitchService _featureSwitchService;
    private readonly IClockService _clockService;
    private readonly IConfiguration _configuration;
    private readonly ITelemetryService _telemetryService;
    private readonly ConcurrentDictionary<(string RoomId, string UserId), PendingBotAction> _pendingActions = new();

    // Autofac passes every action that a module registered
    public BotActionRunner(IEnumerable<IBotAction> actions, IFeatureSwitchService featureSwitchService,
        IClockService clockService, IConfiguration configuration, ITelemetryService telemetryService)
    {
        _actionsByName = actions.ToDictionary(action => action.Name);
        _featureSwitchService = featureSwitchService;
        _clockService = clockService;
        _configuration = configuration;
        _telemetryService = telemetryService;
    }

    public IReadOnlyList<LanguageModelTool> GetToolsFor(IContext context)
    {
        return _actionsByName.Values
            .Where(action => IsAllowed(action, context))
            .Select(action => new LanguageModelTool(action.Name, action.Description, action.ParametersJsonSchema))
            .ToList();
    }

    public async Task<string> RunAsync(IContext context, LanguageModelToolCall toolCall,
        CancellationToken cancellationToken = default)
    {
        // The model only sees the actions the sender may use, but it can still name another one
        if (!_actionsByName.TryGetValue(toolCall.Name ?? string.Empty, out var action) || !IsAllowed(action, context))
        {
            Log.Warning("{User} cannot use the action {Action} the model called", context.Sender.UserId,
                toolCall.Name);
            // The model can make names up: they would each be a new series
            _telemetryService.RecordBotAction(action?.Name ?? "unknown", "denied");
            return $"The action {toolCall.Name} does not exist or this user may not use it.";
        }

        if (!IsJsonObject(toolCall.ArgumentsJson))
        {
            _telemetryService.RecordBotAction(action.Name, "invalid_arguments");
            return $"The arguments of {action.Name} must be a JSON object matching its schema.";
        }

        if (!action.RequiresConfirmation)
        {
            return await ExecuteAsync(action, context, toolCall.ArgumentsJson, cancellationToken);
        }

        _telemetryService.RecordBotAction(action.Name, "awaiting_confirmation");
        _pendingActions[(context.RoomId, context.Sender.UserId)] = new PendingBotAction(action.Name,
            toolCall.ArgumentsJson, _clockService.CurrentUtcDateTime + CONFIRMATION_DELAY);
        Log.Information("Action {Action} waits for {User}'s confirmation in {Room}: {Arguments}", action.Name,
            context.Sender.UserId, context.RoomId, toolCall.ArgumentsJson);
        return $"Not done yet: this action needs the user's confirmation. Tell them what it will do and that they " +
               $"must type {_configuration.Trigger}confirm within {CONFIRMATION_DELAY.TotalMinutes} minutes.";
    }

    public async Task<string> ConfirmAsync(IContext context, CancellationToken cancellationToken = default)
    {
        if (!_pendingActions.TryRemove((context.RoomId, context.Sender.UserId), out var pendingAction)
            || pendingAction.ExpiresAt < _clockService.CurrentUtcDateTime)
        {
            return null;
        }

        // Ranks and feature switches can change while the action waits
        if (!_actionsByName.TryGetValue(pendingAction.ActionName, out var action) || !IsAllowed(action, context))
        {
            return $"The action {pendingAction.ActionName} is no longer available.";
        }

        return await ExecuteAsync(action, context, pendingAction.ArgumentsJson, cancellationToken);
    }

    private bool IsAllowed(IBotAction action, IContext context)
    {
        if (!context.HasRankOrHigher(action.RequiredRank) || (action.IsWhitelistOnly && !context.IsSenderWhitelisted))
        {
            return false;
        }

        var category = CommandCategories.FromNamespace(action.GetType().Namespace);
        return string.IsNullOrEmpty(category)
               || _featureSwitchService.IsFeatureEnabled(category)
               || context.IsSenderWhitelisted;
    }

    private async Task<string> ExecuteAsync(IBotAction action, IContext context, string argumentsJson,
        CancellationToken cancellationToken)
    {
        Log.Information("Running action {Action} for {User} in {Room}: {Arguments}", action.Name,
            context.Sender.UserId, context.RoomId, argumentsJson);
        using var activity = _telemetryService.StartActivity("bot_action.execute");
        activity?.SetTag("action", action.Name);
        activity?.SetTag("room", context.RoomId);
        using var arguments = JsonDocument.Parse(argumentsJson);
        try
        {
            var result = await action.ExecuteAsync(context, arguments.RootElement, cancellationToken);
            _telemetryService.RecordBotAction(action.Name, "ok");
            return result;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            activity?.AddException(exception);
            _telemetryService.RecordBotAction(action.Name, "failed");
            Log.Error(exception, "Action {Action} failed with arguments {Arguments}", action.Name, argumentsJson);
            return $"The action {action.Name} failed.";
        }
    }

    private static bool IsJsonObject(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
