using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Battles.Tournaments;

/// <summary>
/// Makes the bot join the room's tournament, as the jointour command does.
/// </summary>
public class JoinTournamentAction : IBotAction
{
    private readonly ITournamentPlayingService _tournamentPlayingService;

    public JoinTournamentAction(ITournamentPlayingService tournamentPlayingService)
    {
        _tournamentPlayingService = tournamentPlayingService;
    }

    public string Name => "join_tournament";

    public string Description =>
        "Make the bot's own battle account join this room's tournament during its signups: the bot then plays " +
        "its matches with its AI.";

    public string ParametersJsonSchema => """{ "type": "object", "properties": {} }""";

    public Rank RequiredRank => Rank.Driver;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (context.IsPrivateMessage)
        {
            return Task.FromResult("The bot joins a tournament from its room, not in private messages.");
        }

        return Task.FromResult(_tournamentPlayingService.Join(context.RoomId) switch
        {
            TournamentJoinResult.Joining => "The bot is joining this room's tournament.",
            TournamentJoinResult.NoTournament => "There is no tournament in this room.",
            TournamentJoinResult.AlreadyJoined => "The bot is already in this room's tournament.",
            TournamentJoinResult.AlreadyStarted => "This room's tournament already started: it cannot be joined.",
            _ => "The bot only plays tournaments in " +
                 $"{string.Join(", ", TournamentPlayingService.SUPPORTED_FORMAT_IDS.Order(StringComparer.Ordinal))}."
        });
    }
}
