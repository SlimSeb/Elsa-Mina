using System.Net;
using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Showdown;

/// <summary>
/// Shows a trainer avatar's sprite in the chat, as the showavy command does.
/// </summary>
public class ShowAvatarAction : IBotAction
{
    private const char CUSTOM_AVATAR_PREFIX = '#';

    private readonly IHttpService _httpService;

    public ShowAvatarAction(IHttpService httpService)
    {
        _httpService = httpService;
    }

    public string Name => "show_avatar";

    public string Description =>
        "Show a Showdown trainer avatar's sprite in the chat, by the avatar's name (e.g. lucas, cynthia-gen4, red). " +
        "For a user's avatar, get its name with user_details first. Custom avatars cannot be shown.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "avatar": { "type": "string", "description": "The avatar's name, e.g. lucas, cynthia-gen4" }
          },
          "required": ["avatar"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var argument = arguments.ReadString("avatar");
        if (argument.StartsWith(CUSTOM_AVATAR_PREFIX))
        {
            return $"{argument} is a custom avatar: those cannot be shown.";
        }

        // Only what an avatar's name holds, so that the name cannot change the message the bot sends
        var avatar = new string(argument.ToLowerInvariant()
            .Where(character => char.IsAsciiLetterOrDigit(character) || character == '-')
            .ToArray());
        if (avatar.Length == 0)
        {
            return "Missing the avatar's name.";
        }

        var avatarUrl = string.Format(ShowAvatarCommand.AVATAR_URL_TEMPLATE, avatar);
        try
        {
            await _httpService.SendForStringAsync(HttpRequest.Get(avatarUrl), cancellationToken);
        }
        catch (HttpException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            return $"There is no avatar named {avatar}.";
        }

        context.Reply($"!show {avatarUrl}", rankAware: true);
        return $"The avatar {avatar} is shown in the chat.";
    }
}
