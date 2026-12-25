using System.Text.Json;
using ElsaMina.Commands.TeamBuilding;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Teams;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

/// <summary>
/// The released model through the C# port gives the teams, likelihoods, spreads and win chances Python gave.
/// </summary>
public class TeamBuildingParityTest
{
    private static readonly string DIRECTORY = Path.Join(AppContext.BaseDirectory, "Models", "TeamBuilderV1");

    private static readonly string FIXTURE_PATH = Path.Join(AppContext.BaseDirectory, "Commands", "TeamBuilding",
        "Fixtures", "TeamBuilderV1.json");

    private OnnxTeamNetworks _networks;
    private TeamBuilderResources _resources;
    private TeamGenerator _generator;
    private SetFinisher _setFinisher;
    private WinPredictor _winPredictor;

    private static List<TeamBuildingFixtureCase> Cases() =>
        JsonSerializer.Deserialize<TeamBuildingFixture>(File.ReadAllBytes(FIXTURE_PATH)).Cases;

    [OneTimeSetUp]
    public void OneTimeSetUp()
    {
        var options = new TeamBuilderOptions(DIRECTORY);
        var randomService = new RandomService();
        _networks = new OnnxTeamNetworks(options);
        _resources = new TeamBuilderResources(options);
        _generator = new TeamGenerator(_networks, _resources, randomService);
        _setFinisher = new SetFinisher(_resources, randomService);
        _winPredictor = new WinPredictor(_networks, _resources);
    }

    [OneTimeTearDown]
    public void OneTimeTearDown() => _networks.Dispose();

    [TestCaseSource(nameof(Cases))]
    public void Test_Fill_ShouldGivePythonsTeam_WhenTemperatureIsZero(TeamBuildingFixtureCase expected)
    {
        // Act
        var team = _generator.Fill(expected.Partial.Select(slot => slot.ToSlot()).ToList(), temperature: 0);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            // In any order: blank Pokémon are tied, and the processor's rounding decides which one is filled first
            Assert.That(team.Slots.Select(Describe),
                Is.EquivalentTo(expected.Slots.Select(slot => Describe(slot.ToSlot()))));
            Assert.That(team.LogLikelihood, Is.EqualTo(expected.LogLikelihood).Within(0.01));
        }
    }

    [TestCaseSource(nameof(Cases))]
    public void Test_FindAnalysisSpread_ShouldGivePythonsSpread(TeamBuildingFixtureCase expected)
    {
        // Act
        var spreads = expected.Slots.Select(slot => _setFinisher.FindAnalysisSpread(slot.ToSlot())).ToList();

        // Assert
        Assert.That(spreads.Select(spread => spread == null ? null : Describe(spread.Nature, spread.EffortValues)),
            Is.EqualTo(expected.Spreads.Select(spread =>
                spread == null ? null : Describe(spread.Nature, spread.EffortValues))));
    }

    [TestCaseSource(nameof(Cases))]
    public void Test_Estimate_ShouldGivePythonsWinChance(TeamBuildingFixtureCase expected)
    {
        // Arrange
        var team = expected.Slots.Select(slot => slot.ToSlot()).ToList();

        // Act
        var estimate = _winPredictor.Estimate(team);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(estimate.WinChance, Is.EqualTo(expected.WinProbability).Within(1e-4));
            Assert.That(_winPredictor.Compare(team, team), Is.EqualTo(0.5).Within(1e-6));
        }
    }

    [Test]
    public async Task Test_BuildAsync_ShouldGiveCompleteTeams_WhenTheServerAcceptsThem()
    {
        // Arrange
        var legalityChecker = Substitute.For<ITeamLegalityChecker>();
        legalityChecker.ValidateAsync(default, default).ReturnsForAnyArgs(true);
        using var service =
            new TeamBuilderService(_generator, _setFinisher, _winPredictor, _resources, legalityChecker);

        // Act
        var team = await service.BuildAsync([new TeamSlot { Species = "gholdengo" }]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(team.IsValidated, Is.True);
            Assert.That(team.Sets, Has.Count.EqualTo(TeamVocabulary.POKEMON_COUNT));
            Assert.That(team.Sets[0].Species, Is.EqualTo("Gholdengo"));
            Assert.That(team.Sets.Select(set => set.Ability), Has.None.Null);
            Assert.That(team.Estimate.WinChance, Is.InRange(0.2, 0.8));
        }
    }

    private static string Describe(TeamSlot slot) =>
        $"{slot.Species} {slot.Item} {slot.Tera} {string.Join('/', slot.Moves.Order(StringComparer.Ordinal))}";

    private static string Describe(string nature, int[] effortValues) => $"{nature} {string.Join('/', effortValues)}";
}
