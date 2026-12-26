using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Announces a hand and passes the board on. The hand is written with its dice, see
/// <see cref="LiarsPokerHand.Parse"/>: <c>-lpb 333</c> for three 3s, <c>-lpb 3335</c> to add a 5 to them.
/// </summary>
[NamedCommand("liarspokerbid", Aliases = ["lpb", "lpbid"])]
public class BidLiarsPokerCommand : LiarsPokerMoveCommand
{
    public BidLiarsPokerCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override async Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument)
    {
        var hand = LiarsPokerHand.Parse(argument);
        return hand is null
            ? new LiarsPokerRejection("liarspoker_bid_unknown")
            : await game.BidAsync(user, hand);
    }
}
