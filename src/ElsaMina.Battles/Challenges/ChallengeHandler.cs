using ElsaMina.Core;
using ElsaMina.Core.Handlers;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Formats;
using ElsaMina.Core.Utils;
using ElsaMina.Logging;

namespace ElsaMina.Battles.Challenges;

/// <summary>
/// A user challenging the bot: "|pm| User| Bot|/challenge gen9ou|...". The challenge is answered in the background:
/// finding a team waits for the server's popups, which arrive on the same lane as this PM. While the bot ladders,
/// challenges are rejected: the bot would play them between its ladder battles, which share its team and the search
/// rate limit.
/// </summary>
public class ChallengeHandler : Handler
{
    private const string CHALLENGE_PREFIX = "/challenge ";

    private readonly IChallengeService _challengeService;
    private readonly IConfiguration _configuration;
    private readonly ILadderingService _ladderingService;
    private readonly IBot _bot;
    private readonly IFormatsManager _formatsManager;

    public ChallengeHandler(IChallengeService challengeService, IConfiguration configuration,
        ILadderingService ladderingService, IBot bot, IFormatsManager formatsManager)
    {
        _challengeService = challengeService;
        _configuration = configuration;
        _ladderingService = ladderingService;
        _bot = bot;
        _formatsManager = formatsManager;
    }

    public override IReadOnlySet<string> HandledMessageTypes { get; } = new HashSet<string> { "pm" };

    public override Task HandleReceivedMessageAsync(string[] parts, string roomId = null,
        CancellationToken cancellationToken = default)
    {
        // pkmn.bot puts the bot in a challenge's battle by itself: its pm only announces it, /accept does nothing
        if (_configuration.IsArena || parts.Length < 5 || parts[1] != "pm" ||
            !parts[4].StartsWith(CHALLENGE_PREFIX, StringComparison.Ordinal))
        {
            return Task.CompletedTask;
        }

        // The sender and receiver come with their rank symbol (" User", "+User")
        var challenger = parts[2][1..].ToLowerAlphaNum();
        var receiver = parts[3][1..].ToLowerAlphaNum();
        var bot = _configuration.Name.ToLowerAlphaNum();
        var format = parts[4][CHALLENGE_PREFIX.Length..].Trim();
        if (challenger == bot || receiver != bot || format.Length == 0)
        {
            return Task.CompletedTask;
        }

        var ladderedFormat = _ladderingService.Format;
        if (!string.IsNullOrEmpty(ladderedFormat))
        {
            RejectWhileLaddering(challenger, format, ladderedFormat);
            return Task.CompletedTask;
        }

        _ = _challengeService.HandleChallengeAsync(challenger, format, CancellationToken.None);
        return Task.CompletedTask;
    }

    private void RejectWhileLaddering(string challenger, string format, string ladderedFormat)
    {
        var ladderedFormatName = _formatsManager.GetCleanFormat(ladderedFormat.ToLowerAlphaNum());
        _bot.Send($"|/reject {challenger}");
        _bot.Send($"|/pm {challenger}, Sorry, I am laddering in {ladderedFormatName}, " +
                  "I do not accept challenges until I stop.");
        Log.Information("Rejected {Challenger}'s challenge in {Format}: laddering in {LadderedFormat}", challenger,
            format, ladderedFormat);
    }
}
