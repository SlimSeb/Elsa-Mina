using System.Runtime.CompilerServices;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.PrivateMessages;
using ElsaMina.Core.Services.Resources;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.UserDetails;
using ElsaMina.Core.Utils;
using ElsaMina.Logging;

namespace ElsaMina.Core.Contexts;

public class ContextFactory : IContextFactory
{
    private const string BOT_MESSAGE_PREFIX = "/botmsg ";

    private readonly IConfiguration _configuration;
    private readonly IRoomsManager _roomsManager;
    private readonly IPmSendersManager _pmSendersManager;
    private readonly ContextDependencies _contextDependencies;

    // Tous les handlers reçoivent le même tableau de parts pour une ligne => on construit le contexte une fois par ligne
    // et on le partage, au lieu d'en refaire un par handler. Les entrées disparaissent avec le tableau
    private readonly ConditionalWeakTable<string[], StrongBox<IContext>> _contextsByMessage = new();

    public ContextFactory(IConfiguration configuration,
        IResourcesService resourcesService,
        IRoomsManager roomsManager,
        IUserDetailsManager userDetailsManager,
        IBot bot,
        IPmSendersManager pmSendersManager)
    {
        _configuration = configuration;
        _roomsManager = roomsManager;
        _pmSendersManager = pmSendersManager;
        _contextDependencies = new ContextDependencies(configuration, resourcesService, roomsManager,
            userDetailsManager, bot);
    }

    public IContext TryBuildContextFromReceivedMessage(string[] parts, string roomId = null)
    {
        return _contextsByMessage
            .GetValue(parts, messageParts => new StrongBox<IContext>(BuildContext(messageParts, roomId)))
            .Value;
    }

    public IContext CreateCommandContext(IContext source, string command, string target)
    {
        var message = $"{_configuration.Trigger}{command} {target}".TrimEnd();
        if (source.IsPrivateMessage)
        {
            return new PmContext(_contextDependencies, message, target, source.Sender, command)
            {
                RawMessage = source.RawMessage
            };
        }

        var room = _roomsManager.GetRoom(source.RoomId);
        if (room == null)
        {
            return null;
        }

        var timestamp = source is RoomContext roomContext
            ? roomContext.Timestamp
            : DateTimeOffset.UtcNow;
        return new RoomContext(_contextDependencies, message, target, source.Sender, command, room,
            timestamp.ToUnixTimeSeconds())
        {
            RawMessage = source.RawMessage
        };
    }

    private IContext BuildContext(string[] parts, string roomId)
    {
        switch (parts.Length)
        {
            case > 1 when parts[1] == "c:":
            {
                var room = _roomsManager.GetRoom(roomId);
                if (room == null)
                {
                    return null;
                }

                if (parts.Length < 5 || !long.TryParse(parts[2], out var timestamp))
                {
                    Log.Warning("Ignoring malformed chat message in room {RoomId}", roomId);
                    return null;
                }

                var userId = parts[3].ToLowerAlphaNum();
                // The message is everything after the 4th pipe. Rejoin so that
                // messages containing '|' are not truncated.
                var message = string.Join("|", parts[4..]);
                var (target, command) = GetTargetAndCommand(message);
                var user = room.Users.GetValueOrDefault(userId);

                if (user == null)
                {
                    Log.Error("Error: User {UserId} not found in room {RoomId}", userId, roomId);
                    return null;
                }

                return new RoomContext(_contextDependencies, message, target, user, command, room, timestamp)
                {
                    RawMessage = string.Join("|", parts)
                };
            }
            case > 3 when parts[1] == "pm":
            {
                // The message is everything after the 4th pipe. Rejoin so that
                // messages containing '|' (e.g. form submissions) are not truncated.
                var message = string.Join("|", parts[4..]);
                if (message.StartsWith(BOT_MESSAGE_PREFIX))
                {
                    message = message[BOT_MESSAGE_PREFIX.Length..];
                }

                var (target, command) = GetTargetAndCommand(message);
                return new PmContext(_contextDependencies, message, target,
                    _pmSendersManager.GetUser(parts[2]), command)
                {
                    RawMessage = string.Join("|", parts)
                };
            }
            default:
                return null;
        }
    }

    private (string, string) GetTargetAndCommand(string message)
    {
        var trigger = _configuration.Trigger;
        return message.StartsWith(trigger)
            ? ParseMessage(message, trigger)
            : (null, null);
    }

    private static (string target, string command) ParseMessage(string message, string trigger)
    {
        var triggerLength = trigger.Length;
        if (message[..triggerLength] != trigger)
        {
            return (null, null);
        }

        var text = message[triggerLength..];
        var spaceIndex = text.IndexOf(' ');
        var command = spaceIndex > 0 ? text[..spaceIndex].ToLower() : text.Trim().ToLower();
        var target = spaceIndex > 0 ? text[(spaceIndex + 1)..] : string.Empty;
        return string.IsNullOrEmpty(command) ? (null, null) : (target, command);
    }
}