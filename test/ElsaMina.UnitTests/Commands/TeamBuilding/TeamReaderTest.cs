using ElsaMina.Commands.TeamBuilding;
using ElsaMina.Commands.TeamBuilding.Data;
using ElsaMina.Commands.Teams.TeamProviders;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public class TeamReaderTest
{
    private const string LINK = "https://pokepast.es/1234";

    private static readonly string[] EXPECTED_SPECIES = ["gholdengo", "keldeo", "roaringmoon"];
    private static readonly string[] EXPECTED_MOVES = ["makeitrain", "trick"];

    private ITeamLinkMatch _link;
    private TeamReader _teamReader;

    [SetUp]
    public void SetUp()
    {
        _link = Substitute.For<ITeamLinkMatch>();
        var factory = Substitute.For<ITeamLinkMatchFactory>();
        factory.FindTeamLinkMatch(Arg.Any<string>()).Returns((ITeamLinkMatch)null);
        factory.FindTeamLinkMatch(LINK).Returns(_link);
        var resources = Substitute.For<ITeamBuilderResources>();
        resources.Data.Returns(new TeamBuilderData
        {
            Species = new Dictionary<string, SpeciesData> { ["gholdengo"] = new(), ["keldeo"] = new() },
            Canonical = new Dictionary<string, string> { ["keldeoresolute"] = "keldeo" },
            BannedSpecies = ["roaringmoon"]
        });
        _teamReader = new TeamReader(factory, resources);
    }

    [Test]
    public async Task Test_ReadAsync_ShouldReadSpecies_WhenSeparatedByCommas()
    {
        // Act
        var team = await _teamReader.ReadAsync("Gholdengo, Keldeo-Resolute, roaring moon");

        // Assert
        Assert.That(team.Select(slot => slot.Species), Is.EqualTo(EXPECTED_SPECIES));
    }

    [Test]
    public async Task Test_ReadAsync_ShouldReadSets_WhenGivenALink()
    {
        // Arrange
        _link.GetTeamExport().ReturnsForAnyArgs(new SharedTeam
        {
            TeamExport = "Goldie (Gholdengo) @ Choice Scarf\nAbility: Good as Gold\nTera Type: Steel\n- Make It Rain\n- Trick"
        });

        // Act
        var team = await _teamReader.ReadAsync(LINK);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(team[0].Species, Is.EqualTo("gholdengo"));
            Assert.That(team[0].Item, Is.EqualTo("choicescarf"));
            Assert.That(team[0].Ability, Is.EqualTo("goodasgold"));
            Assert.That(team[0].Tera, Is.EqualTo("steel"));
            Assert.That(team[0].Moves, Is.EqualTo(EXPECTED_MOVES));
        }
    }

    [TestCase("missingno", "teambuilding_unknown_pokemon")]
    [TestCase("gholdengo,gholdengo,gholdengo,gholdengo,gholdengo,gholdengo,gholdengo", "teambuilding_too_many_pokemon")]
    [TestCase(LINK, "teambuilding_unreadable_link")]
    public void Test_ReadAsync_ShouldSayWhy_WhenTheTeamCannotBeRead(string text, string messageKey)
    {
        // Act
        var exception = Assert.ThrowsAsync<TeamBuilderException>(() => _teamReader.ReadAsync(text));

        // Assert
        Assert.That(exception.MessageKey, Is.EqualTo(messageKey));
    }
}
