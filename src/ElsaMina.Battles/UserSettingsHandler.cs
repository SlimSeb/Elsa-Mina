using System.Text.Json;
using ElsaMina.Core.Handlers;
using ElsaMina.Logging;

namespace ElsaMina.Battles;

/// <summary>
/// Showdown sends |updateuser|NAME|NAMED|AVATAR|SETTINGS on login and whenever the account's settings change: reads
/// its "allowLadderBots" setting.
/// </summary>
public class UserSettingsHandler : Handler
{
    private const int SETTINGS_INDEX = 5;
    private const string ALLOW_LADDER_BOTS = "allowLadderBots";

    private readonly ILadderBotsService _ladderBotsService;

    public UserSettingsHandler(ILadderBotsService ladderBotsService)
    {
        _ladderBotsService = ladderBotsService;
    }

    public override IReadOnlySet<string> HandledMessageTypes { get; } = new HashSet<string> { "updateuser" };

    public override Task HandleReceivedMessageAsync(string[] parts, string roomId = null,
        CancellationToken cancellationToken = default)
    {
        if (parts.Length <= SETTINGS_INDEX)
        {
            return Task.CompletedTask;
        }

        var json = string.Join("|", parts[SETTINGS_INDEX..]);
        try
        {
            using var settings = JsonDocument.Parse(json);
            if (settings.RootElement.ValueKind == JsonValueKind.Object &&
                settings.RootElement.TryGetProperty(ALLOW_LADDER_BOTS, out var allowed) &&
                allowed.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                _ladderBotsService.OnSettingReceived(allowed.GetBoolean());
            }
        }
        catch (JsonException exception)
        {
            Log.Error(exception, "Could not read user settings {Settings}", json);
        }

        return Task.CompletedTask;
    }
}
