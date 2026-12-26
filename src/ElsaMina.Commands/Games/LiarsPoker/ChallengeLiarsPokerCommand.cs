using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Refuses the announcement: the cup is lifted, and whoever was wrong takes the point.
/// </summary>
[NamedCommand("liarspokerliar", Aliases = ["menteur", "liar", "lpl"])]
public class ChallengeLiarsPokerCommand : LiarsPokerMoveCommand
{
    public ChallengeLiarsPokerCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override bool RequiresArgument => false;

    protected override async Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument)
    {
        await game.ChallengeAsync(user);
        return null;
    }
}
