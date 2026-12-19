using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.Ai.Chat;

/// <summary>
/// Runs the action -ask prepared for the sender in this room and kept for their confirmation.
/// </summary>
[NamedCommand("confirm", Aliases = ["confirmaction"])]
public class ConfirmActionCommand : Command
{
    private readonly IBotActionRunner _botActionRunner;

    public ConfirmActionCommand(IBotActionRunner botActionRunner)
    {
        _botActionRunner = botActionRunner;
    }

    // The runner checks the rank of the action itself
    public override Rank RequiredRank => Rank.Regular;
    public override string HelpMessageKey => "confirm_action_help";

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var result = await _botActionRunner.ConfirmAsync(context, cancellationToken);
        if (result == null)
        {
            context.ReplyLocalizedMessage("confirm_action_nothing_pending");
            return;
        }

        // The result can repeat what the model put in the action's arguments
        context.ReplyLocalizedMessage("confirm_action_done", result.ToSafeChatMessage());
    }
}
