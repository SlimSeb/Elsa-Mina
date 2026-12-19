using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Profile;

/// <summary>
/// Shows a user's profile with the profile command, as if the sender typed it.
/// </summary>
public class ShowProfileAction : IBotAction
{
    private const string PROFILE_COMMAND = "profile";

    private readonly ICommandInvoker _commandInvoker;

    public ShowProfileAction(ICommandInvoker commandInvoker)
    {
        _commandInvoker = commandInvoker;
    }

    public string Name => "show_profile";

    public string Description =>
        "Show a user's profile card for this room in the chat: their avatar, title, badges and room stats.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "user": { "type": "string", "description": "Showdown username. For the user talking to you, give their name." }
          },
          "required": ["user"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var userId = arguments.ReadString("user").ToLowerAlphaNum();
        if (userId.Length == 0)
        {
            userId = context.Sender.UserId;
        }

        var isShown = await _commandInvoker.TryInvokeAsync(context, PROFILE_COMMAND, userId, cancellationToken);
        return isShown
            ? $"The profile of {userId} is shown in the chat."
            : "This user may not show profiles here.";
    }
}
