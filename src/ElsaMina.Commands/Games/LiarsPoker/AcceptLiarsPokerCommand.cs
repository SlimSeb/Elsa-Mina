using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Accepts the announcement: the player takes the board and has to announce higher.
/// </summary>
[NamedCommand("liarspokeraccept", Aliases = ["lpa"])]
public class AcceptLiarsPokerCommand : LiarsPokerMoveCommand
{
    public AcceptLiarsPokerCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override bool RequiresArgument => false;

    protected override async Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument)
    {
        await game.AcceptAsync(user);
        return null;
    }
}
