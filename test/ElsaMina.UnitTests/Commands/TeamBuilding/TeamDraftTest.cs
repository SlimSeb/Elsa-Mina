using System.Text.Json;
using ElsaMina.Commands.TeamBuilding;

namespace ElsaMina.UnitTests.Commands.TeamBuilding;

public class TeamDraftTest
{
    private static readonly string SPEC_PATH = new TeamBuilderOptions(
        Path.Join(AppContext.BaseDirectory, "Models", "TeamBuilderV1")).SpecPath;

    private TeamVocabulary _vocabulary;

    [SetUp]
    public void SetUp()
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(SPEC_PATH));
        _vocabulary = new TeamVocabulary(document.RootElement);
    }

    [Test]
    public void Test_Tokens_ShouldHideAbilitiesAsInTraining_WhenTheyAreNotGiven()
    {
        // Arrange
        var expected = Enumerable.Repeat(_vocabulary.MaskToken, TeamVocabulary.POKEMON_COUNT - 1)
            .Prepend(_vocabulary.Token(TeamField.Ability, "goodasgold"));

        // Act
        var draft = new TeamDraft([new TeamSlot { Species = "gholdengo", Ability = "goodasgold" }, new TeamSlot { Species = "greattusk" }],
            _vocabulary);

        // Assert
        Assert.That(draft.Tokens.Chunk(TeamVocabulary.SLOT_COUNT).Select(tokens => tokens[(int)TeamField.Ability]),
            Is.EqualTo(expected));
    }

    [Test]
    public void Test_IsIncomplete_ShouldBeFalse_WhenOnlyAbilitiesAreHidden()
    {
        // Arrange
        var full = new TeamSlot
        {
            Species = "gholdengo", Item = "leftovers", Tera = "steel", Moves = ["makeitrain", "recover", "shadowball", "trick"]
        };

        // Act
        var draft = new TeamDraft(Enumerable.Repeat(full, TeamVocabulary.POKEMON_COUNT).ToList(), _vocabulary);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(draft.IsIncomplete, Is.False);
            Assert.That(new TeamDraft([full], _vocabulary).IsIncomplete, Is.True);
        }
    }
}
