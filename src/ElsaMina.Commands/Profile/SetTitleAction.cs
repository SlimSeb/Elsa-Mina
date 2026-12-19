using System.Net;
using System.Text.Json;
using ElsaMina.Commands.Users.RoomUserData;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Profile;

/// <summary>
/// Sets the title on a user's profile in the room, as the title command does, once the sender confirms. Profiles
/// show titles as HTML: the model's title is encoded, so that it stays text.
/// </summary>
public class SetTitleAction : IBotAction
{
    private readonly IRoomUserDataService _roomUserDataService;

    public SetTitleAction(IRoomUserDataService roomUserDataService)
    {
        _roomUserDataService = roomUserDataService;
    }

    public string Name => "set_title";

    public string Description =>
        "Set the title shown on a user's profile in this room, or remove it with an empty title. Plain text only.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "user": { "type": "string", "description": "Showdown username of whose profile it is" },
            "title": { "type": "string", "description": "The title, empty to remove it" }
          },
          "required": ["user", "title"]
        }
        """;

    public Rank RequiredRank => Rank.Voiced;
    public bool RequiresConfirmation => true;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (context.IsPrivateMessage)
        {
            return "Titles are set in their room, not in private messages.";
        }

        var userId = arguments.ReadString("user").ToLowerAlphaNum();
        if (userId.Length == 0)
        {
            return "Missing the user.";
        }

        var title = new string(arguments.ReadString("title").Where(character => !char.IsControl(character)).ToArray())
            .Trim();
        var encodedTitle = WebUtility.HtmlEncode(title);
        if (encodedTitle.Length > RoomUserDataService.TITLE_MAX_LENGTH)
        {
            return $"The title is too long: {RoomUserDataService.TITLE_MAX_LENGTH} characters at most.";
        }

        await _roomUserDataService.SetUserTitleAsync(context.RoomId, userId, encodedTitle, cancellationToken);
        return title.Length == 0
            ? $"The title of {userId} was removed."
            : $"The title of {userId} is now \"{title}\".";
    }
}
