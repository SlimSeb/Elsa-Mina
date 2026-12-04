using ElsaMina.Battles.Strategies.Gladion;

namespace ElsaMina.UnitTests.Battles.Strategies.Gladion;

/// <summary>
/// Wish read from the lines (tools/gladion/tests/test_search.py checks the same lines with search.pending_wishes).
/// We are p1: Scream Tail against Wo-Chien, a real battle's turns 26 to 28.
/// </summary>
public class PendingWishesTest
{
    private static readonly string[] WISHED =
    [
        "|turn|26", "|move|p2a: Wo-Chien|Ruination|p1a: Scream Tail", "|-damage|p1a: Scream Tail|165/330 par",
        "|move|p1a: Scream Tail|Wish|p1a: Scream Tail", "|upkeep", "|turn|27"
    ];

    private static readonly string[] WISH_FAILED =
    [
        "|move|p1a: Scream Tail|Wish||[still]", "|-fail|p1a: Scream Tail",
        "|-heal|p1a: Scream Tail|330/330 par|[from] move: Wish|[wisher] Scream Tail", "|upkeep", "|turn|28"
    ];

    private static Dictionary<string, (string Wisher, int Turns)> Read(params string[] lines) =>
        PendingWishes.Read(lines.Select(line => line.Split('|')));

    [Test]
    public void Test_Read_ShouldKeepTheWishUntilTheEndOfTheNextTurn()
    {
        // Act
        var usedThisTurn = Read(WISHED[..4]);
        var nextTurn = Read(WISHED);
        var healed = Read([..WISHED, ..WISH_FAILED]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(usedThisTurn["p1"], Is.EqualTo(("Scream Tail", 2)));
            Assert.That(nextTurn["p1"], Is.EqualTo(("Scream Tail", 1)));
            Assert.That(nextTurn, Does.Not.ContainKey("p2"));
            Assert.That(healed, Is.Empty);
        }
    }

    [Test]
    public void Test_Read_ShouldKeepThePendingWish_WhenAnotherOneFails()
    {
        // Act
        var wishes = Read([..WISHED, ..WISH_FAILED[..2]]);

        // Assert
        Assert.That(wishes["p1"], Is.EqualTo(("Scream Tail", 1)));
    }

    [Test]
    public void Test_Read_ShouldStartNoWish_WhenThePokemonCouldNotMove()
    {
        // Act
        var wishes = Read([..WISHED, "|cant|p1a: Scream Tail|par", "|upkeep", "|turn|28"]);

        // Assert
        Assert.That(wishes, Is.Empty);
    }

    [Test]
    public void Test_Read_ShouldCountACalledWish_AndIgnoreAnotherSidesFailure()
    {
        // Act
        var wishes = Read(
            "|turn|3", "|move|p2a: Clefable|Metronome|p2a: Clefable",
            "|move|p2a: Clefable|Wish|p2a: Clefable|[from]move: Metronome",
            "|move|p1a: Garchomp|Stealth Rock|p2a: Clefable", "|-fail|p1a: Garchomp", "|upkeep", "|turn|4");

        // Assert
        Assert.That(wishes, Is.EqualTo(new Dictionary<string, (string, int)> { ["p2"] = ("Clefable", 1) }));
    }
}
