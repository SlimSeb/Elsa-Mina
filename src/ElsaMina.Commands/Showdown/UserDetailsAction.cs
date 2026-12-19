using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.UserDetails;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Showdown;

/// <summary>
/// What Showdown's userdetails says about a user, without the private rooms the bot sees them in.
/// </summary>
public class UserDetailsAction : IBotAction
{
    private const string BATTLE_ROOM_PREFIX = "battle-";

    private readonly IUserDetailsManager _userDetailsManager;

    public UserDetailsAction(IUserDetailsManager userDetailsManager)
    {
        _userDetailsManager = userDetailsManager;
    }

    public string Name => "user_details";

    public string Description =>
        "Get what Showdown shows about a user: whether they are online, their status, global rank and avatar, " +
        "the public rooms they are in and the battles they are playing. Use for questions like \"is X online?\", " +
        "\"where is X?\" or \"what is X playing?\".";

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
            return "Missing the user.";
        }

        var details = await _userDetailsManager.GetUserDetailsAsync(userId, cancellationToken);
        if (details == null)
        {
            return $"Showdown did not answer about {userId}.";
        }

        var name = string.IsNullOrWhiteSpace(details.Name) ? userId : details.Name;
        var lines = new List<string>
        {
            details.Rooms == null ? $"{name} is offline." : $"{name} is online."
        };
        if (!string.IsNullOrWhiteSpace(details.Status))
        {
            lines.Add($"Status: {details.Status}");
        }

        if (!string.IsNullOrWhiteSpace(details.Group))
        {
            lines.Add($"Global rank: {details.Group.Trim()}");
        }

        if (!string.IsNullOrWhiteSpace(details.Avatar))
        {
            lines.Add($"Avatar: {details.Avatar}");
        }

        // Showdown also lists the private rooms the bot shares with them: those stay private
        var publicRooms = (details.Rooms ?? new Dictionary<string, UserDetailsRoomDto>())
            .Where(room => room.Value?.IsPrivate != true)
            .Select(room => room.Key)
            .ToList();
        var battles = publicRooms.Where(IsBattle).Select(RemoveRank).ToList();
        var rooms = publicRooms.Where(room => !IsBattle(room)).ToList();
        if (rooms.Count > 0)
        {
            lines.Add($"Rooms (a symbol before a room is their rank there): {string.Join(", ", rooms)}");
        }

        if (battles.Count > 0)
        {
            lines.Add($"Battles: {string.Join(", ", battles)}");
        }

        return string.Join('\n', lines);
    }

    private static bool IsBattle(string room) => RemoveRank(room).StartsWith(BATTLE_ROOM_PREFIX);

    private static string RemoveRank(string room) =>
        room.Length > 0 && !char.IsAsciiLetterOrDigit(room[0]) ? room[1..] : room;
}
