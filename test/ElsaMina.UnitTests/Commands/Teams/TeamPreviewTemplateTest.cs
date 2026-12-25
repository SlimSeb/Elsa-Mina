using System.Net;
using System.Text.RegularExpressions;
using ElsaMina.Commands.Teams;
using ElsaMina.Core.Services.Teams;
using ElsaMina.UnitTests.Core.Services.Templates;

namespace ElsaMina.UnitTests.Commands.Teams;

public partial class TeamPreviewTemplateTest : TemplateTestBase
{
    private static readonly string[] ExpectedSpecies = ["Pikachu", "Charizard"];

    [Test]
    public async Task Test_Render_ShouldCopyAnImportableTeamOnOneLine_WhenCopyButtonIsShown()
    {
        // Act
        var html = await RenderAsync("Teams/TeamPreview", CreateModel());

        // Assert
        var copiedText = WebUtility.HtmlDecode(CopyButtonRegex().Match(html).Groups["value"].Value);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(copiedText, Does.Not.Contain("\n"));
            Assert.That(ShowdownTeamsUtils.UnpackTeam(copiedText).Select(set => set.Species),
                Is.EqualTo(ExpectedSpecies));
        }
    }

    [Test]
    public async Task Test_Render_ShouldShowEachSetInItsOwnParagraph_WhenTeamIsShown()
    {
        // Act
        var html = WebUtility.HtmlDecode(await RenderAsync("Teams/TeamPreview", CreateModel()));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain(">Pikachu @ Light Ball\nAbility: Static \n- Volt Tackle\n- Iron Tail</p>"));
            Assert.That(html, Does.Contain(">Charizard\nAbility: Blaze \n- Flare Blitz</p>"));
        }
    }

    private static TeamPreviewViewModel CreateModel() => new()
    {
        Culture = Culture,
        Sender = "Sender",
        Team =
        [
            new PokemonSet
            {
                Species = "Pikachu",
                Item = "Light Ball",
                Ability = "Static",
                Moves = ["Volt Tackle", "Iron Tail"]
            },
            new PokemonSet { Species = "Charizard", Ability = "Blaze", Moves = ["Flare Blitz"] }
        ]
    };

    [GeneratedRegex("name=\"copyText\" value=\"(?<value>[^\"]*)\"", RegexOptions.None, 1000)]
    private static partial Regex CopyButtonRegex();
}
