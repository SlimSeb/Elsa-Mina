using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// -winchance [team]: how a gen9ou team does against the ones people play. -winchance [team] vs [team]: against another.
/// </summary>
[NamedCommand("win-chance", Aliases = ["winchance", "win-prediction", "winprediction"])]
public class WinChanceCommand : Command
{
    private const string SEPARATOR = " vs ";

    private readonly ITeamReader _teamReader;
    private readonly IWinPredictor _winPredictor;

    public WinChanceCommand(ITeamReader teamReader, IWinPredictor winPredictor)
    {
        _teamReader = teamReader;
        _winPredictor = winPredictor;
    }

    public override Rank RequiredRank => Rank.Regular;
    public override bool IsAllowedInPrivateMessage => true;
    public override string HelpMessageKey => "teambuilding_win_chance_help";

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var parts = (context.Target ?? string.Empty).Split(SEPARATOR,
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 2)
        {
            ReplyLocalizedHelpMessage(context, rankAware: true);
            return;
        }

        try
        {
            var team = await ReadFullTeamAsync(parts[0], cancellationToken);
            if (parts.Length == 2)
            {
                var opponent = await ReadFullTeamAsync(parts[1], cancellationToken);
                context.ReplyRankAwareLocalizedMessage("teambuilding_head_to_head",
                    _winPredictor.Compare(team, opponent).ToString("P1", context.Culture));
                return;
            }

            var estimate = _winPredictor.Estimate(team);
            context.ReplyRankAwareLocalizedMessage("teambuilding_estimate",
                estimate.WinChance.ToString("P1", context.Culture),
                estimate.BetterThan.ToString("P0", context.Culture));
        }
        catch (TeamBuilderException exception)
        {
            context.ReplyRankAwareLocalizedMessage(exception.MessageKey, exception.Arguments);
        }
    }

    private async Task<IReadOnlyList<TeamSlot>> ReadFullTeamAsync(string text, CancellationToken cancellationToken)
    {
        var team = await _teamReader.ReadAsync(text, cancellationToken);
        return team.Count == TeamVocabulary.POKEMON_COUNT
            ? team
            : throw new TeamBuilderException("teambuilding_incomplete_team");
    }
}
