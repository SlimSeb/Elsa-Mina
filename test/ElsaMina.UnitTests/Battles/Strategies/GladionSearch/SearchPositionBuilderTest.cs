using System.Text.Json;
using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The position search_sim.js rebuilds (tools/gladion/tests/test_search.py checks Python's position_of the same way).
/// </summary>
public class SearchPositionBuilderTest
{
    private static readonly string[] POWER_SUFFIXED_ACTIVE_MOVES = ["return102", "hiddenpowerice60", "glare", "coil"];
    private static readonly string[] POWER_SUFFIXED_BENCH_MOVES = ["frustration102", "toxic", "recover", "haze"];
    private static readonly string[] SIMULATOR_ACTIVE_MOVES = ["return", "hiddenpowerice", "glare", "coil"];
    private static readonly int[] ACTIVE_MOVES_PP = [20, 24, 16, 16];

    private SearchTestBattle _battle;

    [SetUp]
    public void SetUp()
    {
        _battle = new SearchTestBattle();
    }

    [Test]
    public void Test_Build_ShouldDescribeOurTeamFromTheRequest()
    {
        // Act
        var position = SearchPositionBuilder.Build(_battle.Context);

        // Assert
        var ours = position["sides"]["p1"];
        var sandaconda = ours["pokemon"][0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)position["us"], Is.EqualTo("p1"));
            Assert.That((int)position["turn"], Is.EqualTo(1));
            Assert.That((string)sandaconda["name"], Is.EqualTo("Sandaconda"));
            Assert.That((int)sandaconda["level"], Is.EqualTo(84));
            Assert.That((int)sandaconda["hp"], Is.EqualTo(200));
            Assert.That((int)sandaconda["maxhp"], Is.EqualTo(258));
            Assert.That((int)sandaconda["stats"]["spe"], Is.EqualTo(170));
            Assert.That((int)sandaconda["moves"][0]["pp"], Is.EqualTo(12));
            Assert.That((string)sandaconda["teraType"], Is.EqualTo("Water"));
            Assert.That((bool)sandaconda["active"], Is.True);
            Assert.That(ours["pokemon"][1]["moves"][0]["pp"], Is.Null);
            Assert.That((int)ours["size"], Is.EqualTo(2));
        }
    }

    [Test]
    public void Test_Build_ShouldDescribeWhatTheOpponentRevealed()
    {
        // Arrange
        _battle.Apply("|move|p2a: Eelektross|Coil|p2a: Eelektross");
        _battle.Apply("|-boost|p2a: Eelektross|atk|1");
        _battle.Apply("|-sidestart|p1: Elsa|move: Stealth Rock");
        _battle.Apply("|-damage|p2a: Eelektross|70/100");

        // Act
        var position = SearchPositionBuilder.Build(_battle.Context);

        // Assert
        var theirs = position["sides"]["p2"];
        var eelektross = theirs["pokemon"][0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)eelektross["name"], Is.EqualTo("Eelektross"));
            Assert.That((string)eelektross["moves"][0]["id"], Is.EqualTo("coil"));
            Assert.That((double)eelektross["hpFraction"], Is.EqualTo(0.7).Within(1e-9));
            Assert.That((int)eelektross["boosts"]["atk"], Is.EqualTo(1));
            Assert.That(eelektross["item"], Is.Null);
            Assert.That((int)theirs["size"], Is.EqualTo(6));
            Assert.That((int)position["sides"]["p1"]["conditions"]["stealthrock"], Is.EqualTo(1));
        }
    }

    [Test]
    public void Test_Build_ShouldCountProtectsInARow_WhenTheActivesProtected()
    {
        // Arrange
        _battle.Apply("|move|p1a: Sandaconda|Protect|p1a: Sandaconda");
        _battle.Apply("|-singleturn|p1a: Sandaconda|Protect");
        _battle.Apply("|move|p2a: Eelektross|Detect|p2a: Eelektross");
        _battle.Apply("|-singleturn|p2a: Eelektross|Detect");
        _battle.Apply("|turn|2");
        _battle.Apply("|move|p2a: Eelektross|Detect|p2a: Eelektross");
        _battle.Apply("|-singleturn|p2a: Eelektross|Detect");
        _battle.Apply("|move|p1a: Sandaconda|Earthquake|p2a: Eelektross");
        _battle.Apply("|-activate|p2a: Eelektross|move: Protect");
        _battle.Apply("|turn|3");

        // Act
        var position = SearchPositionBuilder.Build(_battle.Context);

        // Assert
        var sandaconda = position["sides"]["p1"]["pokemon"][0];
        var eelektross = position["sides"]["p2"]["pokemon"][0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(sandaconda["volatiles"].AsArray().Select(entry => (string)entry["id"]),
                Does.Not.Contain("stall"));
            var stall = eelektross["volatiles"].AsArray().Single(entry => (string)entry["id"] == "stall");
            Assert.That((int)stall["count"], Is.EqualTo(2));
        }
    }

    [Test]
    public void Test_Build_ShouldWriteTheEncore_WithItsMoveAndTurnsLeft()
    {
        // Arrange: Eelektross uses Coil, then gets encored into it
        _battle.Apply("|move|p2a: Eelektross|Coil|p2a: Eelektross");
        _battle.Apply("|-boost|p2a: Eelektross|atk|1");
        _battle.Apply("|move|p1a: Sandaconda|Encore|p2a: Eelektross");
        _battle.Apply("|-start|p2a: Eelektross|Encore");
        _battle.Apply("|turn|2");

        // Act
        var position = SearchPositionBuilder.Build(_battle.Context);

        // Assert
        var encore = position["sides"]["p2"]["pokemon"][0]["volatiles"].AsArray()
            .Single(entry => (string)entry["id"] == "encore");
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)encore["move"], Is.EqualTo("coil"));
            Assert.That((int)encore["turns"], Is.EqualTo(3));
            Assert.That(position["sides"]["p1"]["pokemon"][0]["volatiles"].AsArray()
                .Select(entry => (string)entry["id"]), Does.Not.Contain("encore"));
        }
    }

    [Test]
    public void Test_Build_ShouldWriteThePendingWish_OfTheSideThatWished()
    {
        // Arrange
        _battle.Apply("|move|p2a: Eelektross|Wish|p2a: Eelektross");
        _battle.Apply("|upkeep");
        _battle.Apply("|turn|2");

        // Act
        var position = SearchPositionBuilder.Build(_battle.Context);

        // Assert
        var wish = position["sides"]["p2"]["wish"];
        using (Assert.EnterMultipleScope())
        {
            Assert.That((string)wish["wisher"], Is.EqualTo("Eelektross"));
            Assert.That((int)wish["turns"], Is.EqualTo(1));
            Assert.That(position["sides"]["p1"].AsObject().ContainsKey("wish"), Is.False);
        }
    }

    [Test]
    public void Test_Build_ShouldWriteMovesAsTheDexNamesThem_WhenTheTeamListAddsTheirPower()
    {
        // Arrange: in gen 5 to 7 random battles, the team list says "return102" and "hiddenpowerice60" where the
        // active moves say "return" and "hiddenpower"
        _battle.Apply($"|request|{JsonSerializer.Serialize(PowerSuffixedRequest())}");

        // Act
        var position = SearchPositionBuilder.Build(_battle.Context);

        // Assert
        var ours = position["sides"]["p1"]["pokemon"];
        var activeMoves = ours[0]["moves"].AsArray();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(activeMoves.Select(move => (string)move["id"]),
                Is.EqualTo(SIMULATOR_ACTIVE_MOVES));
            Assert.That(activeMoves.Select(move => (int)move["pp"]), Is.EqualTo(ACTIVE_MOVES_PP));
            Assert.That((string)ours[1]["moves"][0]["id"], Is.EqualTo("frustration"));
        }
    }

    private static object PowerSuffixedRequest()
    {
        var stats = new { atk = 250, def = 260, spa = 150, spd = 160, spe = 170 };
        var activeMoves = new[]
        {
            new { move = "Return 102", id = "return", pp = 20 },
            new { move = "Hidden Power Ice", id = "hiddenpower", pp = 24 },
            new { move = "Glare", id = "glare", pp = 16 },
            new { move = "Coil", id = "coil", pp = 16 }
        };
        return new
        {
            active = new[]
            {
                new
                {
                    moves = activeMoves.Select(move => new
                    {
                        move.move, move.id, move.pp, maxpp = move.pp, target = "normal", disabled = false
                    })
                }
            },
            side = new
            {
                name = "Elsa", id = "p1",
                pokemon = new object[]
                {
                    new
                    {
                        ident = "p1: Sandaconda", details = "Sandaconda, L84, M", condition = "200/258", active = true,
                        stats, moves = POWER_SUFFIXED_ACTIVE_MOVES, baseAbility = "shedskin", item = "leftovers",
                        pokeball = "pokeball", ability = "shedskin"
                    },
                    new
                    {
                        ident = "p1: Clodsire", details = "Clodsire, L82, F", condition = "300/300", active = false,
                        stats, moves = POWER_SUFFIXED_BENCH_MOVES, baseAbility = "waterabsorb", item = "leftovers",
                        pokeball = "pokeball", ability = "waterabsorb"
                    }
                }
            },
            rqid = 2
        };
    }

    [Test]
    public void Test_NameOf_ShouldKeepTheNameAfterTheSide()
    {
        // Act & Assert
        Assert.That(SearchPositionBuilder.NameOf("p2a: Iron Valiant"), Is.EqualTo("Iron Valiant"));
    }
}
