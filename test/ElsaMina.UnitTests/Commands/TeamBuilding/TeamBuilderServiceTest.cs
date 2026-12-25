using ElsaMina.Commands.TeamBuilding;
using ElsaMina.Commands.TeamBuilding.Data;
using ElsaMina.Core.Services.Teams;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public class TeamBuilderServiceTest
{
    private static readonly TeamSlot GHOLDENGO = new() { Species = "gholdengo" };

    private ITeamGenerator _generator;
    private ISetFinisher _setFinisher;
    private IWinPredictor _winPredictor;
    private ITeamLegalityChecker _legalityChecker;
    private TeamBuilderService _service;

    [SetUp]
    public void SetUp()
    {
        _generator = Substitute.For<ITeamGenerator>();
        _setFinisher = Substitute.For<ISetFinisher>();
        _winPredictor = Substitute.For<IWinPredictor>();
        _legalityChecker = Substitute.For<ITeamLegalityChecker>();
        var resources = Substitute.For<ITeamBuilderResources>();
        resources.Data.Returns(new TeamBuilderData
        {
            Format = "gen9ou",
            Species = new Dictionary<string, SpeciesData>
            {
                ["gholdengo"] = new()
                {
                    Name = "Gholdengo", Number = 1000, AllMoves = ["trick"],
                    Abilities = new Dictionary<string, double> { ["goodasgold"] = 1 }
                }
            },
            Moves = new Dictionary<string, MoveInfo> { ["trick"] = new() { Name = "Trick" } },
            Items = new Dictionary<string, ItemInfo> { ["leftovers"] = new() { Name = "Leftovers" } }
        });
        var drawn = 0;
        _generator.Fill(default).ReturnsForAnyArgs(_ =>
            new GeneratedTeam([new TeamSlot { Species = $"team{++drawn}" }], 0));
        _winPredictor.Estimate(default).ReturnsForAnyArgs(new WinEstimate(0.5, 0.5));
        _setFinisher.Finish(default).ReturnsForAnyArgs(call =>
            new PokemonSet { Species = call.Arg<TeamSlot>().Species });
        _legalityChecker.ValidateAsync(default, default).ReturnsForAnyArgs(true);
        _service = new TeamBuilderService(_generator, _setFinisher, _winPredictor, resources, _legalityChecker);
    }

    [TearDown]
    public void TearDown() => _service.Dispose();

    [Test]
    public async Task Test_BuildAsync_ShouldGiveTheDrawnTeam_WhenTheServerAcceptsIt()
    {
        // Act
        var team = await _service.BuildAsync([GHOLDENGO]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(team.Sets[0].Species, Is.EqualTo("team1"));
            Assert.That(team.IsValidated, Is.True);
        }
    }

    [Test]
    public async Task Test_BuildAsync_ShouldDrawAnotherTeam_WhenTheServerRejectsOne()
    {
        // Arrange
        _legalityChecker.ValidateAsync(default, default).ReturnsForAnyArgs(false, true);

        // Act
        var team = await _service.BuildAsync([]);

        // Assert
        Assert.That(team.Sets[0].Species, Is.EqualTo("team2"));
    }

    [Test]
    public async Task Test_BuildAsync_ShouldSayTheTeamIsNotValidated_WhenTheServerDoesNotAnswer()
    {
        // Arrange
        _legalityChecker.ValidateAsync(default, default).ReturnsForAnyArgs((bool?)null);

        // Act
        var team = await _service.BuildAsync([]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(team.IsValidated, Is.False);
            await _legalityChecker.ReceivedWithAnyArgs(1).ValidateAsync(default, default);
        }
    }

    [Test]
    public async Task Test_BuildAsync_ShouldStopAfterThreeValidations_WhenAllAreRejected()
    {
        // Arrange
        _legalityChecker.ValidateAsync(default, default).ReturnsForAnyArgs(false);

        // Act
        var exception = Assert.ThrowsAsync<TeamBuilderException>(() => _service.BuildAsync([]));

        // Assert
        Assert.That(exception.MessageKey, Is.EqualTo("teambuilding_no_legal_team"));
        await _legalityChecker.ReceivedWithAnyArgs(3).ValidateAsync(default, default);
    }

    private static IEnumerable<TestCaseData> IllegalCores()
    {
        yield return new TestCaseData(new[] { new TeamSlot { Species = "roaringmoon" } }, "teambuilding_banned_pokemon");
        yield return new TestCaseData(new[] { GHOLDENGO, GHOLDENGO }, "teambuilding_same_pokemon_twice");
        yield return new TestCaseData(new[] { new TeamSlot { Species = "gholdengo", Moves = ["surf"] } },
            "teambuilding_illegal_set");
        yield return new TestCaseData(new[] { new TeamSlot { Species = "gholdengo", Item = "kingsrock" } },
            "teambuilding_illegal_set");
        yield return new TestCaseData(new[] { new TeamSlot { Species = "gholdengo", Ability = "levitate" } },
            "teambuilding_illegal_set");
    }

    [TestCaseSource(nameof(IllegalCores))]
    public void Test_BuildAsync_ShouldRefuseTheCore_WhenItIsIllegal(TeamSlot[] core, string messageKey)
    {
        // Act
        var exception = Assert.ThrowsAsync<TeamBuilderException>(() => _service.BuildAsync(core));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(exception.MessageKey, Is.EqualTo(messageKey));
            Assert.That(_generator.ReceivedCalls(), Is.Empty);
        }
    }
}
