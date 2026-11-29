using ElsaMina.Battles.Chat;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;

namespace ElsaMina.Battles.Commands;

[NamedCommand("battlechat")]
public class BattleChatCommand : Command
{
    private readonly IBattleChatService _battleChatService;

    public BattleChatCommand(IBattleChatService battleChatService)
    {
        _battleChatService = battleChatService;
    }

    public override bool IsWhitelistOnly => true;
    public override bool IsAllowedInPrivateMessage => true;

    public override Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var argument = context.Target?.Trim().ToLowerInvariant();
        switch (argument)
        {
            case null or "":
                _battleChatService.IsEnabled = !_battleChatService.IsEnabled;
                ReplyState(context);
                break;
            case "on":
                _battleChatService.IsEnabled = true;
                ReplyState(context);
                break;
            case "off":
                _battleChatService.IsEnabled = false;
                ReplyState(context);
                break;
            default:
                context.Reply("Usage: battlechat [on|off]. Without an argument, toggles the chat.");
                break;
        }

        return Task.CompletedTask;
    }

    private void ReplyState(IContext context)
    {
        context.Reply(_battleChatService.IsEnabled
            ? "The bot now talks in its battles."
            : "The bot is now silent in its battles.");
    }
}
