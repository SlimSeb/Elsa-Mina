using ElsaMina.Battles;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.Gladion;

/// <summary>
/// The guard's rules on battle lines (tools/gladion/tests/test_analyze_replays.py checks the same rules in
/// analyze_replays.guard_vetoes). We are p1: Sandaconda against Eelektross.
/// </summary>
public class GladionActionGuardTest
{
    private const int EARTHQUAKE = 6;
    private const int STEALTH_ROCK = 7;
    private const int RECOVER = 8;
    private const int SLEEP_TALK = 9;
    private const int COIL = 9;
    private const int TERA_OFFSET = 4;
    private static readonly string[] MOVES = ["earthquake", "stealthrock", "recover", "sleeptalk"];
    private static readonly string[] SPIKES_MOVES = ["earthquake", "spikes"];
    private static readonly string[] CHARGE_MOVES = ["earthquake", "rockblast", "glare", "charge"];
    private static readonly string[] WISH_MOVES = ["earthquake", "wish"];
    private const int WISH = 7;
    private const int TAKE_HEART = 8;
    private const int SUBSTITUTE = 9;
    private static readonly string[] TAKE_HEART_MOVES = ["earthquake", "rockblast", "takeheart", "substitute"];

    private static readonly string[] IMMUNE =
    [
        "|turn|2", "|move|p1a: Sandaconda|Earthquake|p2a: Eelektross",
        "|-immune|p2a: Eelektross|[from] ability: Levitate", "|turn|3"
    ];

    private GladionActionGuard _guard;

    [SetUp]
    public void SetUp()
    {
        _guard = new GladionActionGuard(TestBattleDex.Instance);
    }

    private static BattleContext CreateContext(IEnumerable<string> lines, string condition = "258/258",
        bool forceSwitch = false)
    {
        var context = new BattleContext("battle-gen9randombattle-1") { SideId = "p1" };
        context.Lines.AddRange([
            "|switch|p1a: Sandaconda|Sandaconda, L84|258/258", "|switch|p2a: Eelektross|Eelektross, L87|100/100",
            ..lines
        ]);
        var hp = condition.Split(' ')[0].Split('/');
        context.SidePokemon =
        [
            new BattlePokemonState
            {
                Ident = "p1: Sandaconda", IsActive = true, Condition = condition, CurrentHp = int.Parse(hp[0]),
                MaxHp = int.Parse(hp[1]), Ability = "shedskin"
            }
        ];
        context.ForceSwitchSlots = [forceSwitch];
        return context;
    }

    private static BattleObservation CreateObservation(string[] moves = null)
    {
        var observation = new BattleObservation(84, 39, 81);
        (moves ?? MOVES).CopyTo(observation.MoveSlotIds, 0);
        return observation;
    }

    private IReadOnlyDictionary<int, string> GetVetoes(IEnumerable<string> lines, string condition = "258/258",
        bool forceSwitch = false, string[] moves = null) =>
        _guard.GetVetoes(CreateContext(lines, condition, forceSwitch), CreateObservation(moves));

    private static BattlePokemonState Sandaconda(string condition) => new()
    {
        Ident = "p1: Sandaconda", IsActive = true, Condition = condition, CurrentHp = 200, MaxHp = 258,
        Ability = "shedskin"
    };

    [Test]
    public void Test_GetVetoes_ShouldVetoMoveAndItsTera_WhenItHadNoEffectOnTheSameTarget()
    {
        // Act
        var vetoes = GetVetoes(IMMUNE);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(vetoes[EARTHQUAKE], Is.EqualTo("no effect on Eelektross before"));
            Assert.That(vetoes[EARTHQUAKE + TERA_OFFSET], Is.EqualTo(vetoes[EARTHQUAKE]));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldNotVetoMove_WhenTargetTerastallizedSince()
    {
        // Act
        var vetoes = GetVetoes([..IMMUNE, "|-terastallize|p2a: Eelektross|Ground"]);

        // Assert
        Assert.That(vetoes, Does.Not.ContainKey(EARTHQUAKE));
    }

    [Test]
    public void Test_GetVetoes_ShouldOnlyVetoMove_WhenTheSameTargetIsActive()
    {
        // Arrange
        string[] switchedOut = [..IMMUNE, "|switch|p2a: Rotom|Rotom, L88|100/100"];

        // Act
        var otherTarget = GetVetoes(switchedOut);
        var backIn = GetVetoes([..switchedOut, "|switch|p2a: Eelektross|Eelektross, L87|100/100"]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(otherTarget, Does.Not.ContainKey(EARTHQUAKE));
            Assert.That(backIn, Does.ContainKey(EARTHQUAKE));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoHealingAndSleepTalk_WhenAwakeAtFullHp()
    {
        // Act
        var vetoes = GetVetoes([]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(vetoes[RECOVER], Is.EqualTo("heals at full HP"));
            Assert.That(vetoes[SLEEP_TALK], Is.EqualTo("only works asleep"));
            Assert.That(vetoes, Does.Not.ContainKey(EARTHQUAKE));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoNothing_WhenHurtAndAsleep()
    {
        // Act
        var vetoes = GetVetoes([], "100/258 slp");

        // Assert
        Assert.That(vetoes, Is.Empty);
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoHazard_WhenOpponentSideHasEveryLayer()
    {
        // Arrange
        string[] rocks = ["|-sidestart|p2: Them|move: Stealth Rock"];

        // Act
        var set = GetVetoes(rocks);
        var defogged = GetVetoes([..rocks, "|-sideend|p2: Them|Stealth Rock|[from] move: Defog"]);
        var swapped = GetVetoes([..rocks, "|-swapsideconditions|"]);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(set[STEALTH_ROCK], Is.EqualTo("hazard already set"));
            Assert.That(defogged, Does.Not.ContainKey(STEALTH_ROCK));
            Assert.That(swapped, Does.Not.ContainKey(STEALTH_ROCK));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldCountSpikesLayers()
    {
        // Arrange
        var twoLayers = Enumerable.Repeat("|-sidestart|p2: Them|Spikes", 2).ToList();

        // Act
        var two = GetVetoes(twoLayers, moves: SPIKES_MOVES);
        var three = GetVetoes([..twoLayers, "|-sidestart|p2: Them|Spikes"], moves: SPIKES_MOVES);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(two, Does.Not.ContainKey(STEALTH_ROCK));
            Assert.That(three, Does.ContainKey(STEALTH_ROCK));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoBoostingMove_WhenEveryStatItRaisesIsMaxed()
    {
        // Arrange: a tracked battle, Sandaconda's Coil raises Attack, Defense and accuracy
        var battle = new SearchTestBattle();
        var observation = CreateObservation(SearchTestBattle.SANDACONDA_MOVES);
        battle.Apply("|-boost|p1a: Sandaconda|atk|6");
        battle.Apply("|-boost|p1a: Sandaconda|def|6");
        battle.Apply("|-boost|p1a: Sandaconda|accuracy|5");

        // Act
        var almost = _guard.GetVetoes(battle.Context, observation);
        battle.Apply("|-boost|p1a: Sandaconda|accuracy|1");
        var maxed = _guard.GetVetoes(battle.Context, observation);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(almost, Does.Not.ContainKey(COIL));
            Assert.That(maxed[COIL], Is.EqualTo("boosts already maxed"));
            Assert.That(maxed[COIL + TERA_OFFSET], Is.EqualTo(maxed[COIL]));
            Assert.That(maxed, Does.Not.ContainKey(EARTHQUAKE));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldNotVetoBoostingMove_WhenItDoesMoreThanBoosting()
    {
        // Arrange: Charge also powers up the next Electric move
        var battle = new SearchTestBattle();
        battle.Apply("|-boost|p1a: Sandaconda|spd|6");

        // Act
        var vetoes = _guard.GetVetoes(battle.Context, CreateObservation(CHARGE_MOVES));

        // Assert
        Assert.That(vetoes, Does.Not.ContainKey(COIL));
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoTakeHeart_WhenBothStatsAreMaxedAndNoStatusToCure()
    {
        // Arrange: Take Heart raises Sp. Atk and Sp. Def in its onHit (its data has no boosts) and cures a status
        var battle = new SearchTestBattle();
        var observation = CreateObservation(TAKE_HEART_MOVES);
        battle.Apply("|-boost|p1a: Sandaconda|spa|6");
        battle.Apply("|-boost|p1a: Sandaconda|spd|5");

        // Act
        var almost = _guard.GetVetoes(battle.Context, observation);
        battle.Apply("|-boost|p1a: Sandaconda|spd|1");
        var maxed = _guard.GetVetoes(battle.Context, observation);
        battle.Context.SidePokemon = [Sandaconda("200/258 brn")];
        var burned = _guard.GetVetoes(battle.Context, observation);
        battle.Context.SidePokemon = [Sandaconda("200/258 slp")];
        var asleep = _guard.GetVetoes(battle.Context, observation);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(almost, Does.Not.ContainKey(TAKE_HEART));
            Assert.That(maxed[TAKE_HEART], Is.EqualTo("nothing to raise or cure"));
            Assert.That(maxed[TAKE_HEART + TERA_OFFSET], Is.EqualTo(maxed[TAKE_HEART]));
            Assert.That(burned, Does.Not.ContainKey(TAKE_HEART));
            Assert.That(asleep[TAKE_HEART], Is.EqualTo("nothing to raise or cure"));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoSubstitute_WhileOursIsUp()
    {
        // Arrange
        var battle = new SearchTestBattle();
        var observation = CreateObservation(TAKE_HEART_MOVES);
        battle.Apply("|move|p1a: Sandaconda|Substitute|p1a: Sandaconda");
        battle.Apply("|-start|p1a: Sandaconda|Substitute");

        // Act
        var up = _guard.GetVetoes(battle.Context, observation);
        battle.Apply("|-end|p1a: Sandaconda|Substitute");
        var broken = _guard.GetVetoes(battle.Context, observation);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(up[SUBSTITUTE], Is.EqualTo("substitute already up"));
            Assert.That(up[SUBSTITUTE + TERA_OFFSET], Is.EqualTo(up[SUBSTITUTE]));
            Assert.That(broken, Does.Not.ContainKey(SUBSTITUTE));
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoWish_WhileOursIsPending()
    {
        // Arrange
        string[] wished = ["|turn|2", "|move|p1a: Sandaconda|Wish|p1a: Sandaconda", "|upkeep", "|turn|3"];
        string[] theirs = ["|turn|2", "|move|p2a: Eelektross|Wish|p2a: Eelektross", "|upkeep", "|turn|3"];

        // Act
        var pending = GetVetoes(wished, moves: WISH_MOVES);
        var healed = GetVetoes([..wished, "|move|p1a: Sandaconda|Earthquake|p2a: Eelektross", "|upkeep", "|turn|4"],
            moves: WISH_MOVES);
        var opponentWished = GetVetoes(theirs, moves: WISH_MOVES);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(pending, Is.EqualTo(new Dictionary<int, string>
            {
                [WISH] = "Wish already pending", [WISH + TERA_OFFSET] = "Wish already pending"
            }));
            Assert.That(healed, Is.Empty);
            Assert.That(opponentWished, Is.Empty);
        }
    }

    [Test]
    public void Test_GetVetoes_ShouldVetoEverySwitch_AfterTrappedErrorUntilAnActiveChanges()
    {
        // Arrange
        string[] error = [$"|error|{GladionActionGuard.TRAPPED_ERROR}"];

        // Act
        var trapped = GetVetoes(error);
        var opponentSwitched = GetVetoes([..error, "|switch|p2a: Rotom|Rotom, L88|100/100"]);
        var forced = GetVetoes(error, forceSwitch: true);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Enumerable.Range(0, 6).All(slot => trapped[slot] == "trapped"), Is.True);
            Assert.That(opponentSwitched, Does.Not.ContainKey(0));
            Assert.That(forced, Does.Not.ContainKey(0));
        }
    }
}
