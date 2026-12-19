using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Formats;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using ElsaMina.Core.Utils;
using ElsaMina.Logging;

namespace ElsaMina.Commands.Showdown.Ladder;

[NamedCommand("ladder", "ladderwithbots")]
public class LadderCommand : Command
{
    internal const string LADDER_RESOURCE_URL = "https://pokemonshowdown.com/ladder/{0}.json";
    private const string INCLUDE_BOTS_QUERY_PARAM = "includebots";
    private const int MAX_PLAYERS_WITHOUT_PREFIX = 150;

    private readonly IHttpService _httpService;
    private readonly ITemplatesManager _templatesManager;
    private readonly IFormatsManager _formatsManager;
    private readonly ILadderHistoryManager _ladderHistoryManager;

    public LadderCommand(IHttpService httpService,
        ITemplatesManager templatesManager,
        IFormatsManager formatsManager,
        ILadderHistoryManager ladderHistoryManager)
    {
        _httpService = httpService;
        _templatesManager = templatesManager;
        _formatsManager = formatsManager;
        _ladderHistoryManager = ladderHistoryManager;
    }

    public override bool IsAllowedInPrivateMessage => true;

    public override string HelpMessageKey => "ladder_help";
    public override Rank RequiredRank => Rank.Regular;

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            var parts = context.Target.Split(",");
            var tier = parts[0].ToLowerAlphaNum();
            var prefix = parts.Length > 1 ? parts[1].Trim().ToLower() : string.Empty;
            var request = HttpRequest.Get(string.Format(LADDER_RESOURCE_URL, tier));
            if (context.Command == "ladderwithbots")
            {
                request.WithQueryParameter(INCLUDE_BOTS_QUERY_PARAM, "true");
            }
            var response = await _httpService.SendAsync<LadderDto>(request, cancellationToken);
            var hasPrefix = !string.IsNullOrWhiteSpace(prefix);

            if (response?.Data?.TopList == null)
            {
                context.ReplyLocalizedMessage("ladder_no_players");
                return;
            }

            var players = GetMatchingPlayers(response.Data.TopList, prefix, hasPrefix);
            if (players.Count == 0)
            {
                context.ReplyLocalizedMessage("ladder_no_players");
                return;
            }

            ApplyTrends(tier, prefix, hasPrefix, players);

            var template = await _templatesManager.GetTemplateAsync("Showdown/Ladder/LadderTable",
                new LadderTableViewModel
                {
                    Culture = context.Culture,
                    ShowInnerRanking = hasPrefix,
                    Format = _formatsManager.GetCleanFormat(response.Data.Format),
                    TopList = players
                });

            context.ReplyHtml(template.RemoveNewlines().RemoveWhitespacesBetweenTags().CollapseAttributeWhitespace(),
                rankAware: true);
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Failed to get Ladder");
            context.ReplyLocalizedMessage("ladder_error");
        }
    }

    private static List<LadderPlayerDto> GetMatchingPlayers(IEnumerable<LadderPlayerDto> topList, string prefix,
        bool hasPrefix)
    {
        var index = 0;
        var innerIndex = 0;
        var players = new List<LadderPlayerDto>();
        foreach (var player in topList)
        {
            index++;
            if (player.Username.ToLower().Trim().StartsWith(prefix))
            {
                innerIndex++;
                player.Index = index;
                player.InnerIndex = innerIndex;
                players.Add(player);
            }

            // limit when there's no prefix because the message becomes too big (> 100KB)
            if (!hasPrefix && index >= MAX_PLAYERS_WITHOUT_PREFIX)
            {
                break;
            }
        }

        return players;
    }

    private void ApplyTrends(string tier, string prefix, bool hasPrefix, List<LadderPlayerDto> players)
    {
        var previousEntries = _ladderHistoryManager.GetPreviousEntriesAndSave(tier, players);
        var previousPlacements = _ladderHistoryManager.GetPreviousPlacementsAndSave(tier, players);
        var previousPrefixedPlacements = hasPrefix
            ? _ladderHistoryManager.GetPreviousPrefixedPlacementsAndSave(tier, prefix, players)
            : null;
        foreach (var player in players)
        {
            var playerId = GetPlayerId(player);
            if (string.IsNullOrWhiteSpace(playerId))
            {
                continue;
            }

            if (previousEntries.TryGetValue(playerId, out var previousElo))
            {
                var currentElo = (int)Math.Round(player.Elo, MidpointRounding.AwayFromZero);
                player.EloDifference = currentElo - previousElo;
            }

            if (previousPlacements.TryGetValue(playerId, out var previousPlacement))
            {
                // différence positive => amélioration
                player.IndexDifference = previousPlacement - player.Index;
            }

            if (hasPrefix && previousPrefixedPlacements != null &&
                previousPrefixedPlacements.TryGetValue(playerId, out var previousPrefixedPlacement))
            {
                // différence positive => amélioration
                player.InnerIndexDifference = previousPrefixedPlacement - player.InnerIndex;
            }
        }
    }

    private static string GetPlayerId(LadderPlayerDto player)
    {
        var playerId = string.IsNullOrWhiteSpace(player.UserId)
            ? string.Empty
            : player.UserId.ToLowerAlphaNum();
        if (!string.IsNullOrWhiteSpace(playerId))
        {
            return playerId;
        }

        return string.IsNullOrWhiteSpace(player.Username)
            ? string.Empty
            : player.Username.ToLowerAlphaNum();
    }
}