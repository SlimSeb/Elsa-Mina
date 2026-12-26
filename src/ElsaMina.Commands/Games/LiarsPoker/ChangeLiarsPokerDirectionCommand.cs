using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Lets the starter of a round send the board the other way around the table.
/// </summary>
[NamedCommand("liarspokerdirection", Aliases = ["lpdir"])]
public class ChangeLiarsPokerDirectionCommand : LiarsPokerMoveCommand
{
    public ChangeLiarsPokerDirectionCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override bool RequiresArgument => false;

    protected override async Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument)
    {
        await game.ChangeDirectionAsync(user);
        return null;
    }
}
