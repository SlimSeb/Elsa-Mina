using System.Text.Json;
using System.Text.Json.Nodes;
using ElsaMina.Commands.Profile.EditProfilePanel;
using ElsaMina.Commands.Users.RoomUserData;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Profile;

/// <summary>
/// Changes the sender's own profile in the room, like the setprofilecolor, setprofilelabelcolor, setprofiletextcolor
/// and setemoji commands, in one call.
/// </summary>
public class EditMyProfileAction : IBotAction
{
    private const string BACKGROUND_COLOR = "background_color";
    private const string LABEL_COLOR = "label_color";
    private const string TEXT_COLOR = "text_color";
    private const string EMOJI = "emoji";
    private const string NONE = "none";

    private static readonly string PARAMETERS_SCHEMA = new JsonObject
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            [BACKGROUND_COLOR] = ColorSchema(EditProfilePanelCommand.PROFILE_COLORS, "Background of the profile card"),
            [LABEL_COLOR] = ColorSchema(EditProfilePanelCommand.PROFILE_LABEL_COLORS, "Color of the labels"),
            [TEXT_COLOR] = ColorSchema(EditProfilePanelCommand.PROFILE_TEXT_COLORS, "Color of the text"),
            [EMOJI] = new JsonObject
            {
                ["type"] = "string",
                ["description"] = "A single emoji shown on the profile, or none to remove it"
            }
        }
    }.ToJsonString();

    private readonly IRoomUserDataService _roomUserDataService;

    public EditMyProfileAction(IRoomUserDataService roomUserDataService)
    {
        _roomUserDataService = roomUserDataService;
    }

    public string Name => "edit_my_profile";

    public string Description =>
        "Change the user's own profile card in this room (the one the profile command shows): background, label " +
        "and text colors, emoji. Only fill what the user asks to change; none removes a setting. Pick the closest " +
        "color offered when the user names another one.";

    public string ParametersJsonSchema => PARAMETERS_SCHEMA;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var roomId = context.RoomId;
        var userId = context.Sender.UserId;
        var changes = new List<string>();
        var errors = new List<string>();

        await SetColorAsync(arguments, BACKGROUND_COLOR, EditProfilePanelCommand.PROFILE_COLORS, changes, errors,
            color => _roomUserDataService.SetUserBackgroundColorAsync(roomId, userId, color, cancellationToken));
        await SetColorAsync(arguments, LABEL_COLOR, EditProfilePanelCommand.PROFILE_LABEL_COLORS, changes, errors,
            color => _roomUserDataService.SetUserLabelColorAsync(roomId, userId, color, cancellationToken));
        await SetColorAsync(arguments, TEXT_COLOR, EditProfilePanelCommand.PROFILE_TEXT_COLORS, changes, errors,
            color => _roomUserDataService.SetUserTextColorAsync(roomId, userId, color, cancellationToken));

        var emoji = arguments.ReadString(EMOJI);
        if (emoji.Length > 0)
        {
            var isRemoved = emoji.Equals(NONE, StringComparison.OrdinalIgnoreCase);
            if (isRemoved || emoji.IsSingleEmoji())
            {
                await _roomUserDataService.SetUserEmojiAsync(roomId, userId, isRemoved ? string.Empty : emoji,
                    cancellationToken);
                changes.Add(isRemoved ? "emoji removed" : $"emoji {emoji}");
            }
            else
            {
                errors.Add($"{emoji} is not a single emoji");
            }
        }

        if (changes.Count == 0 && errors.Count == 0)
        {
            return "Nothing to change: give at least one setting.";
        }

        var result = changes.Count > 0 ? $"Profile updated: {string.Join(", ", changes)}." : "Profile unchanged.";
        return errors.Count > 0 ? $"{result} Not done: {string.Join("; ", errors)}." : result;
    }

    private static async Task SetColorAsync(JsonElement arguments, string name,
        IReadOnlyDictionary<string, string> colors, List<string> changes, List<string> errors,
        Func<string, Task> setColor)
    {
        var colorKey = arguments.ReadString(name).ToLowerInvariant();
        if (colorKey.Length == 0)
        {
            return;
        }

        if (colorKey == NONE)
        {
            await setColor(string.Empty);
            changes.Add($"{name} removed");
        }
        else if (colors.TryGetValue(colorKey, out var colorValue))
        {
            await setColor(colorValue);
            changes.Add($"{name} {colorKey}");
        }
        else
        {
            errors.Add($"{colorKey} is not a {name}, the choices are {string.Join(", ", colors.Keys)}");
        }
    }

    private static JsonObject ColorSchema(IReadOnlyDictionary<string, string> colors, string description)
    {
        return new JsonObject
        {
            ["type"] = "string",
            ["enum"] = new JsonArray(colors.Keys.Append(NONE).Select(key => (JsonNode)key).ToArray()),
            ["description"] = description
        };
    }
}
