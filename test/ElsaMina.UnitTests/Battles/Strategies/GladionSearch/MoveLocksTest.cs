using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// Encore and Disable read from the lines (tools/gladion/tests/test_search.py checks the same lines with
/// search.move_locks). We are p1: Jumpluff against Cobalion.
/// </summary>
public class MoveLocksTest
{
    private static readonly string[] START =
    [
        "|switch|p1a: Jumpluff|Jumpluff, L87|100/100", "|switch|p2a: Cobalion|Cobalion, L80|100/100", "|turn|1",
        "|move|p2a: Cobalion|Calm Mind|p2a: Cobalion", "|-boost|p2a: Cobalion|spa|1", "|upkeep", "|turn|2"
    ];

    private static readonly string[] ENCORED_FIRST =
    [
        ..START, "|move|p1a: Jumpluff|Encore|p2a: Cobalion", "|-start|p2a: Cobalion|Encore",
        "|move|p2a: Cobalion|Calm Mind|p2a: Cobalion", "|upkeep", "|turn|3"
    ];

    private static List<(string Id, string Move, int Turns)> Read(string side, params string[] lines) =>
        MoveLocks.Read(lines.Select(line => line.Split('|')))[side]
            .Select(entry => ((string)entry["id"], (string)entry["move"], (int)entry["turns"]))
            .ToList();

    [Test]
    public void Test_Read_ShouldLockTheLastMoveForThreeTurns_WhenEncoredBeforeMoving()
    {
        // Act
        var locks = Read("p2", ENCORED_FIRST);

        // Assert: 3 turns from turn 2, one end of turn passed
        Assert.That(locks, Is.EqualTo(new List<(string, string, int)> { ("encore", "calmmind", 2) }));
    }

    [Test]
    public void Test_Read_ShouldLockForOneMoreTurn_WhenEncoredAfterMoving()
    {
        // Act
        var locks = Read("p2", [
            ..START, "|move|p2a: Cobalion|Flash Cannon|p1a: Jumpluff", "|move|p1a: Jumpluff|Encore|p2a: Cobalion",
            "|-start|p2a: Cobalion|Encore", "|upkeep", "|turn|3"
        ]);

        // Assert
        Assert.That(locks, Is.EqualTo(new List<(string, string, int)> { ("encore", "flashcannon", 3) }));
    }

    [Test]
    public void Test_Read_ShouldDropTheEncore_WhenItEndsOrThePokemonLeaves()
    {
        // Act
        var ended = Read("p2", [..ENCORED_FIRST, "|-end|p2a: Cobalion|Encore", "|turn|4"]);
        var switched = Read("p2", [..ENCORED_FIRST, "|switch|p2a: Rotom|Rotom-Wash, L86|100/100", "|turn|4"]);
        var expired = Read("p2", [..ENCORED_FIRST, "|turn|4", "|turn|5"]);
        var mine = Read("p1", ENCORED_FIRST);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(ended, Is.Empty);
            Assert.That(switched, Is.Empty);
            Assert.That(expired, Is.Empty);
            Assert.That(mine, Is.Empty);
        }
    }

    [Test]
    public void Test_Read_ShouldKeepTheDisabledMove_WithItsTurnsLeft()
    {
        // Act: Disable after Cobalion moved (5 turns); Cursed Body on the attacker as it moves (4)
        var disabled = Read("p2", [
            ..START, "|move|p2a: Cobalion|Flash Cannon|p1a: Jumpluff", "|move|p1a: Jumpluff|Disable|p2a: Cobalion",
            "|-start|p2a: Cobalion|Disable|Flash Cannon", "|upkeep", "|turn|3"
        ]);
        var cursed = Read("p1", [
            ..START, "|move|p1a: Jumpluff|Acrobatics|p2a: Cobalion", "|-damage|p2a: Cobalion|60/100",
            "|-start|p1a: Jumpluff|Disable|Acrobatics|[from] ability: Cursed Body|[of] p2a: Cobalion", "|upkeep",
            "|turn|3"
        ]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(disabled, Is.EqualTo(new List<(string, string, int)> { ("disable", "flashcannon", 4) }));
            Assert.That(cursed, Is.EqualTo(new List<(string, string, int)> { ("disable", "acrobatics", 3) }));
        }
    }
}
