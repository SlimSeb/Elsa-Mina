using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Base for the moves of a turn. A refused move is explained where it was typed: in private for the
/// buttons of the player's page.
/// </summary>
public abstract class LiarsPokerMoveCommand : GameActionCommandBase<ILiarsPokerGame>
{
    protected LiarsPokerMoveCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override async Task ExecuteAsync(IContext context, ILiarsPokerGame game, string argument)
    {
        var rejection = await PlayAsync(game, context.Sender, argument);
        if (rejection is not null)
        {
            context.ReplyLocalizedMessage(rejection.MessageKey, rejection.Arguments);
        }
    }

    /// <returns>Why the move was refused, <c>null</c> when there is nothing to say about it.</returns>
    protected abstract Task<LiarsPokerRejection> PlayAsync(ILiarsPokerGame game, IUser user, string argument);

    /// <summary>
    /// Reads dice numbers separated by spaces, skipping what is not a number: the game refuses a
    /// selection that is empty or not on the board.
    /// </summary>
    protected static IReadOnlyList<int> ParseDiceNumbers(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(token => int.TryParse(token, out var number) ? number : 0)
            .ToList();
}
