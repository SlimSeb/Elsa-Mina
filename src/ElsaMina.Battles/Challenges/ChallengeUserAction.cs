using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Formats;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Utils;

namespace ElsaMina.Battles.Challenges;

public class ChallengeUserAction : IBotAction
{
    private readonly IChallengeService _challengeService;
    private readonly IFormatsManager _formatsManager;
    private readonly ILadderingService _ladderingService;

    public ChallengeUserAction(IChallengeService challengeService, IFormatsManager formatsManager,
        ILadderingService ladderingService)
    {
        _challengeService = challengeService;
        _formatsManager = formatsManager;
        _ladderingService = ladderingService;
    }

    public string Name => "challenge_user";

    public string Description =>
        "Send a Pokémon Showdown battle challenge from the bot to a user, who battles the bot's AI. Use when " +
        "someone asks the bot to battle or challenge them (or, for staff, someone else). Not for accepting a " +
        "challenge: the bot accepts those by itself.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "user": { "type": "string", "description": "Showdown username to challenge. 'me' means the user talking to you: give their name." },
            "format": { "type": "string", "description": "Showdown format id, e.g. gen9randombattle (the default when none is given), gen9ou, gen9ubers" }
          },
          "required": ["user", "format"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var user = arguments.ReadString("user").ToLowerAlphaNum();
        var format = arguments.ReadString("format").ToLowerAlphaNum();
        if (user.Length == 0 || format.Length == 0)
        {
            return "Missing the user or the format.";
        }

        // Challenges are unsolicited for their target: below driver, users can only ask for their own
        if (user != context.Sender.UserId && !context.HasRankOrHigher(Rank.Driver))
        {
            return "Users can only ask the bot to challenge themselves.";
        }

        // As for accepting: the bot's ladder battles share its team and the search rate limit
        if (!string.IsNullOrEmpty(_ladderingService.Format))
        {
            return "The bot is laddering and does not challenge anyone until it stops.";
        }

        // Unknown when the server has not sent its formats yet: the server checks the format then
        var formats = _formatsManager.Formats.Select(name => name.ToLowerAlphaNum()).ToHashSet();
        if (formats.Count > 0 && !formats.Contains(format))
        {
            return $"There is no format {format} on the server.";
        }

        return await _challengeService.ChallengeAsync(user, format, cancellationToken) switch
        {
            ChallengeResult.Sent => $"Challenge sent to {user} in {format}. They have to accept it in their client.",
            ChallengeResult.NoTeam => $"The bot has no valid team for {format}.",
            _ => "The bot could not check its teams for this format right now, try again in a few minutes."
        };
    }
}
