using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Looks under the cup, which commits the player to rolling at least one die.
/// </summary>
[NamedCommand("liarspokerlook", Aliases = ["lplook"])]
public class LookLiarsPokerCommand : LiarsPokerMoveCommand
{
    public LookLiarsPokerCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override bool RequiresArgument => false;

    protected override async Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument)
    {
        await game.LookAsync(user);
        return null;
    }
}
