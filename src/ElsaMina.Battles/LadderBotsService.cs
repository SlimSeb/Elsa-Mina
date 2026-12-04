using ElsaMina.Core;
using ElsaMina.Logging;

namespace ElsaMina.Battles;

public class LadderBotsService : ILadderBotsService
{
    private const string ALLOW_COMMAND = "|/noreply /allowbots";
    private const string BLOCK_COMMAND = "|/noreply /blockbots";

    private readonly IBot _bot;

    public LadderBotsService(IBot bot)
    {
        _bot = bot;
    }

    public bool? AreBotsAllowed { get; private set; }

    public void SetBotsAllowed(bool allowed)
    {
        _bot.Send(allowed ? ALLOW_COMMAND : BLOCK_COMMAND);
    }

    public void OnSettingReceived(bool allowed)
    {
        if (AreBotsAllowed != allowed)
        {
            Log.Information("Ladder bots {Setting}", allowed ? "allowed" : "blocked");
        }

        AreBotsAllowed = allowed;
    }
}
