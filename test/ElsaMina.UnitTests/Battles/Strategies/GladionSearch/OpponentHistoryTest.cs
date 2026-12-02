using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The opponent's earlier choices in the current matchup (tools/gladion/tests/test_search.py checks the same lines
/// with search.opponent_history). We are p1: Lunala against Terapagos and Giratina.
/// </summary>
public class OpponentHistoryTest
{
    private static readonly string[] LINES =
    [
        "|switch|p1a: Lunala|Lunala, L80|100/100", "|switch|p2a: Terapagos|Terapagos, L77|100/100", "|turn|1",
        // Lunala vs Terapagos: switches to Giratina
        "|switch|p2a: Giratina|Giratina-Origin, L72|100/100", "|move|p1a: Lunala|Focus Blast|p2a: Giratina",
        "|-immune|p2a: Giratina", "|upkeep", "|turn|2",
        // Lunala vs Giratina (another matchup): switches back
        "|switch|p2a: Terapagos|Terapagos, L77|100/100", "|move|p1a: Lunala|Moongeist Beam|p2a: Terapagos",
        "|-immune|p2a: Terapagos", "|upkeep", "|turn|3",
        // Lunala vs Terapagos: terastallizes and attacks after our move
        "|-terastallize|p2a: Terapagos|Stellar", "|move|p1a: Lunala|Calm Mind|p1a: Lunala",
        "|move|p2a: Terapagos|Tera Starstorm|p1a: Lunala", "|-damage|p1a: Lunala|50/100", "|upkeep", "|turn|4",
        // Lunala vs Terapagos: U-turn, then the switch it makes is no choice
        "|move|p2a: Terapagos|U-turn|p1a: Lunala", "|switch|p2a: Giratina|Giratina-Origin, L72|100/100", "|upkeep",
        "|turn|5",
        // Lunala vs Giratina: can't move, faints, Terapagos replaces it
        "|cant|p2a: Giratina|par", "|move|p1a: Lunala|Moongeist Beam|p2a: Giratina", "|faint|p2a: Giratina",
        "|upkeep", "|switch|p2a: Terapagos|Terapagos, L77|100/100", "|turn|6",
        // Lunala vs Terapagos: locked into Outrage, no choice
        "|move|p2a: Terapagos|Outrage|p1a: Lunala|[from]lockedmove", "|upkeep", "|turn|7"
    ];

    private static Dictionary<string, int> Read(string[] lines, string ours = "p1") =>
        OpponentHistory.InCurrentMatchup(lines.Select(line => line.Split('|')), ours);

    [Test]
    public void Test_InCurrentMatchup_ShouldCountTheOpponentsChoices_WhenTheSameTwoPokemonFacedEachOther()
    {
        // Act
        var choices = Read(LINES);

        // Assert
        Assert.That(choices, Is.EqualTo(new Dictionary<string, int>
        {
            ["Giratina"] = 1, ["terastarstorm+tera"] = 1, ["uturn"] = 1
        }));
    }

    [Test]
    public void Test_InCurrentMatchup_ShouldOnlyCountTheCurrentMatchup()
    {
        // Arrange: Giratina is in front at turn 5
        var giratinaInFront = LINES.Take(Array.IndexOf(LINES, "|turn|5") + 1).ToArray();

        // Act
        var choices = Read(giratinaInFront);

        // Assert
        Assert.That(choices, Is.EqualTo(new Dictionary<string, int> { ["Terapagos"] = 1 }));
    }

    [Test]
    public void Test_InCurrentMatchup_ShouldBeEmpty_WhenOurSideIsUnknown()
    {
        // Act
        var choices = Read(LINES, null);

        // Assert
        Assert.That(choices, Is.Empty);
    }
}
