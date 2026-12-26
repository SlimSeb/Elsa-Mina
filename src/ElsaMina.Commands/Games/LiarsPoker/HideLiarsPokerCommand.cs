using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Slides dice that are in the open under the cup without rolling them, e.g. <c>-lphide 1 4</c>.
/// </summary>
[NamedCommand("liarspokerhide", Aliases = ["lphide"])]
public class HideLiarsPokerCommand : LiarsPokerMoveCommand
{
    public HideLiarsPokerCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument) =>
        game.HideAsync(user, ParseDiceNumbers(argument));
}
