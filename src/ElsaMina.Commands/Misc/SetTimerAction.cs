using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Misc;

/// <summary>
/// Starts a timer with the timer command, as if the user typed it.
/// </summary>
public class SetTimerAction : IBotAction
{
    private const string TIMER_COMMAND = "timer";

    private readonly ICommandInvoker _commandInvoker;

    public SetTimerAction(ICommandInvoker commandInvoker)
    {
        _commandInvoker = commandInvoker;
    }

    public string Name => "set_timer";

    public string Description =>
        "Start a timer: the bot pings the user in this room when it ends. Use for reminders and countdowns. The " +
        "ping only names the user, it does not repeat a message.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "duration": { "type": "string", "description": "e.g. 10min, 1h 30min, 45secs, 2 days" }
          },
          "required": ["duration"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var duration = arguments.ReadString("duration");
        var timeSpan = duration.ToTimeSpan();
        if (timeSpan == null || timeSpan.Value <= TimeSpan.Zero)
        {
            return $"Could not read the duration \"{duration}\": write it like 10min, 1h 30min or 45secs.";
        }

        var isStarted = await _commandInvoker.TryInvokeAsync(context, TIMER_COMMAND, duration, cancellationToken);
        return isStarted
            ? $"Timer started for {timeSpan.Value}: the bot pings the user when it ends."
            : "This user may not start a timer here.";
    }
}
