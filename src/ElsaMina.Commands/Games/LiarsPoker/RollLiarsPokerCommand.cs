using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Rolls dice by number, in the open or under the cup: <c>-lproll open 1 4</c>, <c>-lproll cup 2</c>.
/// </summary>
[NamedCommand("liarspokerroll", Aliases = ["lproll"])]
public class RollLiarsPokerCommand : LiarsPokerMoveCommand
{
    public const string UNDER_THE_CUP = "cup";
    public const string IN_THE_OPEN = "open";

    public RollLiarsPokerCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override async Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument)
    {
        var parts = argument.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var place = parts.Length == 2 ? parts[0].ToLowerInvariant() : null;
        if (place is not (UNDER_THE_CUP or IN_THE_OPEN))
        {
            return new LiarsPokerRejection("liarspoker_roll_syntax", LiarsPokerConstants.DICE_COUNT);
        }

        return await game.RollAsync(user, ParseDiceNumbers(parts[1]), isHidden: place == UNDER_THE_CUP);
    }
}
