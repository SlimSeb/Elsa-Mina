using ElsaMina.Commands.Arcade.Events;
using ElsaMina.Commands.EventAnnounces;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Opens a lobby. An optional argument sets how many points eliminate a player.
/// </summary>
[NamedCommand("liarspoker", Aliases = ["liarpoker", "pokermenteur"])]
public class StartLiarsPokerCommand : GameCommand
{
    private readonly Func<LiarsPokerGame> _gameFactory;
    private readonly IArcadeEventsService _arcadeEventsService;
    private readonly IEventAnnouncer _eventAnnouncer;

    public StartLiarsPokerCommand(Func<LiarsPokerGame> gameFactory,
        IArcadeEventsService arcadeEventsService,
        IEventAnnouncer eventAnnouncer)
    {
        _gameFactory = gameFactory;
        _arcadeEventsService = arcadeEventsService;
        _eventAnnouncer = eventAnnouncer;
    }

    public override Rank RequiredRank => Rank.Voiced;
    public override string HelpMessageKey => "liarspoker_help";

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        if (context.Room is null)
        {
            return;
        }

        if (_arcadeEventsService.AreGamesMuted(context.RoomId))
        {
            context.ReplyLocalizedMessage("games_muted_event");
            return;
        }

        if (context.Room.Game is ILiarsPokerGame)
        {
            context.ReplyLocalizedMessage("liarspoker_already_running");
            return;
        }

        if (context.Room.Game is not null)
        {
            context.ReplyLocalizedMessage("liarspoker_other_game_running");
            return;
        }

        var maxPoints = LiarsPokerConstants.DEFAULT_MAX_POINTS;
        var argument = context.Target?.Trim();
        if (!string.IsNullOrEmpty(argument)
            && (!int.TryParse(argument, out maxPoints)
                || maxPoints is < 1 or > LiarsPokerConstants.HIGHEST_MAX_POINTS))
        {
            context.ReplyLocalizedMessage("liarspoker_points_invalid", LiarsPokerConstants.HIGHEST_MAX_POINTS);
            return;
        }

        var game = _gameFactory();
        game.Context = context;
        game.MaxPoints = maxPoints;
        context.Room.Game = game;

        await _eventAnnouncer.AnnounceToLinkedRoomsAsync(context.RoomId, EventAnnounceType.Game,
            "liarspoker_started_in", [context.RoomId], cancellationToken);

        context.ReplyLocalizedMessage("liarspoker_game_created", context.Sender.Name);
        await game.BeginJoinPhaseAsync();
    }
}
