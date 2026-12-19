using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using ElsaMina.Core.Utils;
using ElsaMina.DataAccess;
using Microsoft.EntityFrameworkCore;

namespace ElsaMina.Commands.Badges.HallOfFame;

[NamedCommand("halloffame", "hof", "hall-of-fame")]
public class HallOfFameCommand : Command
{
    private readonly ITemplatesManager _templatesManager;
    private readonly IBotDbContextFactory _dbContextFactory;

    public HallOfFameCommand(ITemplatesManager templatesManager, IBotDbContextFactory dbContextFactory)
    {
        _templatesManager = templatesManager;
        _dbContextFactory = dbContextFactory;
    }

    public override Rank RequiredRank => Rank.Regular;
    public override bool IsAllowedInPrivateMessage => true;
    public override string HelpMessageKey => "hall_of_fame_help_message";

    public override async Task RunAsync(IContext context, CancellationToken cancellationToken = default)
    {
        var targetRoomId = string.IsNullOrWhiteSpace(context.Target)
            ? context.RoomId
            : context.Target.ToLowerAlphaNum();
        await using var dbContext = await _dbContextFactory.CreateDbContextAsync(cancellationToken);
        var trophies = (await dbContext.Badges
                .Include(badge => badge.BadgeHolders)
                .ThenInclude(badgeHolding => badgeHolding.RoomUser.User)
                .Where(badge => badge.RoomId == targetRoomId && badge.IsTrophy)
                .ToArrayAsync(cancellationToken))
            .OrderBy(badge => badge.Name, RomanNumeralSuffixComparer.INSTANCE)
            .ToArray();

        if (trophies.Length == 0)
        {
            context.ReplyLocalizedMessage("hall_of_fame_no_trophies", targetRoomId);
            return;
        }

        var template = await _templatesManager.GetTemplateAsync("Badges/HallOfFame/HallOfFame", new HallOfFameViewModel
        {
            Culture = context.Culture,
            SortedPlayerRecords = HallOfFameRanking.Rank(trophies)
        });
        context.ReplyHtml(template.RemoveNewlines().RemoveWhitespacesBetweenTags().CollapseAttributeWhitespace(),
            rankAware: true);
    }
}