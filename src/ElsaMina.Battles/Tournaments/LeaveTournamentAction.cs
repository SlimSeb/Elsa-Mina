using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Battles.Tournaments;

/// <summary>
/// Makes the bot leave the room's tournament, as the leavetour command does.
/// </summary>
public class LeaveTournamentAction : IBotAction
{
    private readonly ITournamentPlayingService _tournamentPlayingService;

    public LeaveTournamentAction(ITournamentPlayingService tournamentPlayingService)
    {
        _tournamentPlayingService = tournamentPlayingService;
    }

    public string Name => "leave_tournament";

    public string Description =>
        "Make the bot's own battle account leave this room's tournament, forfeiting it if it has started.";

    public string ParametersJsonSchema => """{ "type": "object", "properties": {} }""";

    public Rank RequiredRank => Rank.Driver;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (context.IsPrivateMessage)
        {
            return Task.FromResult("The bot leaves a tournament from its room, not in private messages.");
        }

        return Task.FromResult(_tournamentPlayingService.Leave(context.RoomId)
            ? "The bot is leaving this room's tournament."
            : "The bot is not in this room's tournament.");
    }
}
