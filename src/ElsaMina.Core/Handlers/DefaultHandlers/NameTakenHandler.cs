using ElsaMina.Core.Services.System;
using ElsaMina.Logging;

namespace ElsaMina.Core.Handlers.DefaultHandlers;

public sealed class NameTakenHandler : Handler
{
    private readonly ISystemService _systemService;

    public NameTakenHandler(ISystemService systemService)
    {
        _systemService = systemService;
    }

    public override IReadOnlySet<string> HandledMessageTypes { get; } = new HashSet<string> { "nametaken" };

    public override Task HandleReceivedMessageAsync(string[] parts, string roomId = null, CancellationToken cancellationToken = default)
    {
        if (parts.Length >= 2 && parts[1] == "nametaken")
        {
            // |nametaken|NAME|REASON: pkmn.bot gives the reason (wrong token, too many logins...)
            var reason = parts.Length > 3 ? string.Join("|", parts[3..]) : string.Empty;
            Log.Error("Login failed, check username or password validity. Exiting. Reason: {0}", reason);
            _systemService.Kill();
        }

        return Task.CompletedTask;
    }
}
