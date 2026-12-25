using ElsaMina.Commands.Teams;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using ElsaMina.Core.Utils;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// -buildteam gholdengo, great tusk: a gen9ou team around a core, or that finishes the team of a link.
/// </summary>
[NamedCommand("build-team", Aliases = ["buildteam", "generate-team", "generateteam"])]
public class BuildTeamCommand : Command
{
    private readonly ITeamReader _teamReader;
    private readonly ITeamBuilderService _teamBuilderService;
    private readonly ITemplatesManager _templatesManager;

    public BuildTeamCommand(ITeamReader teamReader, ITeamBuilderService teamBuilderService,
        ITemplatesManager templatesManager)
    {
        _teamReader = teamReader;
        _teamBuilderService = teamBuilderService;
        _templatesManager = templatesManager;
    }

    public override Rank RequiredRank => Rank.Regular;
    public override bool IsAllowedInPrivateMessage => true;
    public override string HelpMessageKey => "teambuilding_build_help";

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        BuiltTeam team;
        try
        {
            var core = await _teamReader.ReadAsync(context.Target ?? string.Empty, cancellationToken);
            team = await _teamBuilderService.BuildAsync(core, cancellationToken);
        }
        catch (TeamBuilderException exception)
        {
            context.ReplyRankAwareLocalizedMessage(exception.MessageKey, exception.Arguments);
            return;
        }

        var template = await _templatesManager.GetTemplateAsync("Teams/TeamPreview", new TeamPreviewViewModel
        {
            Culture = context.Culture,
            Sender = context.Sender.Name,
            Team = team.Sets
        });
        context.ReplyHtml(template.RemoveNewlines(), rankAware: true);
        context.ReplyRankAwareLocalizedMessage("teambuilding_estimate",
            team.Estimate.WinChance.ToString("P1", context.Culture),
            team.Estimate.BetterThan.ToString("P0", context.Culture));
        if (!team.IsValidated)
        {
            context.ReplyRankAwareLocalizedMessage("teambuilding_not_validated");
        }
    }
}
