using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Games.Tarot;

/// <summary>
/// Announces a slam in two steps: without argument it asks the taker to confirm, <c>confirm</c>
/// announces it and <c>cancel</c> withdraws the request.
/// </summary>
[NamedCommand("tarotchelem", Aliases = ["tarotslam"])]
public class AnnounceSlamTarotCommand : GameActionCommandBase<ITarotGame>
{
    public const string CONFIRM_ARGUMENT = "confirm";
    public const string CANCEL_ARGUMENT = "cancel";

    public AnnounceSlamTarotCommand(IRoomsManager roomsManager) : base(roomsManager)
    {
    }

    protected override async Task ExecuteAsync(IContext context, ITarotGame game, string argument)
    {
        switch (argument.ToLowerAlphaNum())
        {
            case CONFIRM_ARGUMENT:
                await game.AnnounceSlamAsync(context.Sender, confirmed: true);
                break;
            case CANCEL_ARGUMENT:
                await game.CancelSlamAsync(context.Sender);
                break;
            default:
                await game.AnnounceSlamAsync(context.Sender, confirmed: false);
                break;
        }
    }
}
