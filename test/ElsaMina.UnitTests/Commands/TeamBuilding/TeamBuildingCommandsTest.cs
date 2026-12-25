using System.Globalization;
using ElsaMina.Commands.TeamBuilding;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Teams;
using ElsaMina.Core.Services.Templates;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public class TeamBuildingCommandsTest
{
    private static readonly WinEstimate ESTIMATE = new(0.512, 0.7);

    private IContext _context;
    private ITeamReader _teamReader;
    private ITeamBuilderService _teamBuilderService;
    private IWinPredictor _winPredictor;
    private BuildTeamCommand _buildTeamCommand;
    private WinChanceCommand _winChanceCommand;

    [SetUp]
    public void SetUp()
    {
        _context = Substitute.For<IContext>();
        _context.Culture.Returns(CultureInfo.InvariantCulture);
        _teamReader = Substitute.For<ITeamReader>();
        _teamReader.ReadAsync(default).ReturnsForAnyArgs(Enumerable.Repeat(new TeamSlot(), 6).ToList());
        _teamBuilderService = Substitute.For<ITeamBuilderService>();
        _winPredictor = Substitute.For<IWinPredictor>();
        _winPredictor.Estimate(default).ReturnsForAnyArgs(ESTIMATE);
        _winPredictor.Compare(default, default).ReturnsForAnyArgs(0.55);
        var templatesManager = Substitute.For<ITemplatesManager>();
        templatesManager.GetTemplateAsync(default, default(object)).ReturnsForAnyArgs("<b>team</b>");
        _buildTeamCommand = new BuildTeamCommand(_teamReader, _teamBuilderService, templatesManager);
        _winChanceCommand = new WinChanceCommand(_teamReader, _winPredictor);
    }

    [Test]
    public void Test_RequiredRank_ShouldBeRegular()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_buildTeamCommand.RequiredRank, Is.EqualTo(Rank.Regular));
            Assert.That(_winChanceCommand.RequiredRank, Is.EqualTo(Rank.Regular));
        }
    }

    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public async Task Test_BuildTeam_ShouldShowTheTeamAndItsChance(bool isValidated, int warnings)
    {
        // Arrange
        _teamBuilderService.BuildAsync(default).ReturnsForAnyArgs(
            new BuiltTeam([new PokemonSet { Species = "Gholdengo" }], ESTIMATE, isValidated));

        // Act
        await _buildTeamCommand.RunAsync(_context);

        // Assert
        _context.Received(1).ReplyHtml("<b>team</b>", rankAware: true);
        _context.Received(1).ReplyRankAwareLocalizedMessage("teambuilding_estimate", Arg.Any<object[]>());
        _context.Received(warnings).ReplyRankAwareLocalizedMessage("teambuilding_not_validated", Arg.Any<object[]>());
    }

    [Test]
    public async Task Test_BuildTeam_ShouldSayWhy_WhenTheCoreIsRefused()
    {
        // Arrange
        _teamBuilderService.BuildAsync(default).ThrowsAsyncForAnyArgs(
            new TeamBuilderException("teambuilding_banned_pokemon", "roaringmoon", "gen9ou"));

        // Act
        await _buildTeamCommand.RunAsync(_context);

        // Assert
        _context.Received(1).ReplyRankAwareLocalizedMessage("teambuilding_banned_pokemon", "roaringmoon", "gen9ou");
        _context.DidNotReceiveWithAnyArgs().ReplyHtml(default);
    }

    [TestCase("a team", "teambuilding_estimate")]
    [TestCase("a team vs another", "teambuilding_head_to_head")]
    [TestCase("a vs b vs c", "teambuilding_win_chance_help")]
    [TestCase("", "teambuilding_win_chance_help")]
    public async Task Test_WinChance_ShouldAnswerForOneOrTwoTeams(string target, string messageKey)
    {
        // Arrange
        _context.Target.Returns(target);

        // Act
        await _winChanceCommand.RunAsync(_context);

        // Assert
        Assert.That(_context.ReceivedCalls().SelectMany(call => call.GetArguments()), Has.Member(messageKey));
    }

    [Test]
    public async Task Test_WinChance_ShouldReplyWithRankAwareHelp_WhenThereIsNoTeam()
    {
        // Arrange
        _context.Target.Returns(string.Empty);
        _context.GetString("teambuilding_win_chance_help").Returns("help");

        // Act
        await _winChanceCommand.RunAsync(_context);

        // Assert
        _context.Received(1).Reply("help", rankAware: true);
    }

    [Test]
    public async Task Test_WinChance_ShouldAskForSixPokemon_WhenTheTeamIsIncomplete()
    {
        // Arrange
        _context.Target.Returns("gholdengo");
        _teamReader.ReadAsync(default).ReturnsForAnyArgs([new TeamSlot()]);

        // Act
        await _winChanceCommand.RunAsync(_context);

        // Assert
        _context.Received(1).ReplyRankAwareLocalizedMessage("teambuilding_incomplete_team", Arg.Any<object[]>());
        _winPredictor.DidNotReceiveWithAnyArgs().Estimate(default);
    }
}
