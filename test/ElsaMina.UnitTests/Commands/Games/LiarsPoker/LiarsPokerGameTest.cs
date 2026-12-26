using System.Globalization;
using ElsaMina.Commands.Games.LiarsPoker;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.LiarsPoker;

[TestFixture]
public class LiarsPokerGameTest
{
    private static readonly int[] AllDice = [1, 2, 3, 4, 5];
    private static readonly int[] FirstDie = [1];
    private static readonly int[] SecondDie = [2];
    private static readonly int[] FirstThreeDice = [1, 2, 3];
    private static readonly int[] LastTwoDice = [4, 5];
    private static readonly int[] OpeningValues = [1, 1, 2, 3, 4];
    private static readonly int[] ValuesAfterOneRoll = [1, 1, 2, 6, 4];
    private static readonly int[] LastStandValues = [6, 6, 3, 2, 1];
    private static readonly string[] OptionsOverThreeThreesWithAFive = ["3336", "444", "555", "666"];

    private Queue<int> _rolls;
    private ITemplatesManager _templatesManager;
    private IContext _context;
    private LiarsPokerGame _game;

    [SetUp]
    public void SetUp()
    {
        _rolls = new Queue<int>();
        // ShuffleInPlace is a no-op: the players keep the order they joined in.
        var randomService = Substitute.For<IRandomService>();
        randomService.NextInt(1, 7).Returns(_ => _rolls.Dequeue());

        _templatesManager = Substitute.For<ITemplatesManager>();
        _templatesManager.GetTemplateAsync(Arg.Any<string>(), Arg.Any<object>()).Returns(string.Empty);

        var configuration = Substitute.For<IConfiguration>();
        configuration.Name.Returns("ElsaMina");
        configuration.Trigger.Returns("-");

        _context = Substitute.For<IContext>();
        _context.RoomId.Returns("testroom");
        _context.Culture.Returns(CultureInfo.InvariantCulture);
        _context.GetString(Arg.Any<string>(), Arg.Any<object[]>()).Returns(callInfo => callInfo.ArgAt<string>(0));

        _game = new LiarsPokerGame(randomService, _templatesManager, configuration) { Context = _context };
    }

    [TearDown]
    public async Task TearDown() => await _game.CancelAsync();

    private static IUser User(string id)
    {
        var user = Substitute.For<IUser>();
        user.UserId.Returns(id);
        user.Name.Returns(id);
        return user;
    }

    private async Task StartAsync(int playerCount = 3, int maxPoints = LiarsPokerConstants.DEFAULT_MAX_POINTS)
    {
        _game.MaxPoints = maxPoints;
        for (var i = 1; i <= playerCount; i++)
        {
            await _game.JoinAsync(User($"player{i}"));
        }

        await _game.StartAsync(_game.Players[0].User);
    }

    private void NextRolls(string values)
    {
        foreach (var value in values)
        {
            _rolls.Enqueue(value - '0');
        }
    }

    private Task<LiarsPokerRejection> RollAsync(int[] dice, bool isHidden) =>
        _game.RollAsync(_game.CurrentPlayer.User, dice, isHidden);

    private Task<LiarsPokerRejection> BidAsync(string token) =>
        _game.BidAsync(_game.CurrentPlayer.User, LiarsPokerHand.Parse(token));

    /// <summary>
    /// The current player rolls the five dice, the first three under the cup, and announces.
    /// </summary>
    private async Task OpenRoundAsync(string dice, string bid)
    {
        NextRolls(dice);
        await RollAsync(FirstThreeDice, isHidden: true);
        await RollAsync(LastTwoDice, isHidden: false);
        await BidAsync(bid);
    }

    private Task AcceptAsync() => _game.AcceptAsync(_game.CurrentPlayer.User);

    private Task ChallengeAsync() => _game.ChallengeAsync(_game.CurrentPlayer.User);

    private LiarsPokerPlayer Player(int number) => _game.Players[number - 1];

    #region Lobby and opening

    [Test]
    public async Task Test_Start_ShouldFail_WhenThereIsASinglePlayer()
    {
        await StartAsync(playerCount: 1);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(LiarsPokerPhase.Lobby));
            _context.Received(1).ReplyLocalizedMessage("liarspoker_start_not_enough_players", Arg.Any<object[]>());
        }
    }

    [Test]
    public async Task Test_Start_ShouldLetTheFirstPlayerOpenTheRound()
    {
        await StartAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(LiarsPokerPhase.Opening));
            Assert.That(_game.RoundNumber, Is.EqualTo(1));
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(1)));
            Assert.That(_game.Dice.Select(die => die.Value), Is.All.Zero);
        }
    }

    [Test]
    public async Task Test_Bid_ShouldBeRefused_WhileTheOpeningDiceAreNotAllRolled()
    {
        await StartAsync();
        NextRolls("333");
        await RollAsync(FirstThreeDice, isHidden: true);

        var rejection = await BidAsync("33");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejection.MessageKey, Is.EqualTo("liarspoker_bid_roll_first"));
            Assert.That(_game.CurrentBid, Is.Null);
        }
    }

    [Test]
    public async Task Test_Bid_ShouldPassTheBoardOn_WhateverTheDiceAre()
    {
        await StartAsync();

        await OpenRoundAsync("12346", bid: "66666");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(LiarsPokerPhase.Deciding));
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(2)));
            Assert.That(_game.CurrentBid, Is.EqualTo(new LiarsPokerBid(Player(1), LiarsPokerHand.Highest)));
        }
    }

    [Test]
    public async Task Test_ChangeDirection_ShouldSendTheBoardTheOtherWayAround()
    {
        await StartAsync();

        await _game.ChangeDirectionAsync(Player(1).User);
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();
        await BidAsync("22");

        Assert.That(_game.CurrentPlayer, Is.SameAs(Player(2)), "player 1, then player 3, then player 2");
    }

    [Test]
    public async Task Test_ChangeDirection_ShouldBeIgnored_OnceTheRoundIsOpen()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();

        await _game.ChangeDirectionAsync(Player(2).User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CanChangeDirection, Is.False);
            Assert.That(_game.NextPlayer, Is.SameAs(Player(3)));
        }
    }

    #endregion

    #region Rolling again

    [Test]
    public async Task Test_Bid_ShouldBeAllowedWithoutRolling_WhenThePlayerDidNotLookUnderTheCup()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();

        var rejection = await BidAsync("22");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejection, Is.Null);
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(3)));
        }
    }

    [Test]
    public async Task Test_Bid_ShouldRequireARoll_WhenThePlayerLookedUnderTheCup()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();
        await _game.LookAsync(Player(2).User);

        var rejectionBeforeRoll = await BidAsync("22");
        NextRolls("6");
        await RollAsync(FirstDie, isHidden: false);
        var rejectionAfterRoll = await BidAsync("22");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejectionBeforeRoll.MessageKey, Is.EqualTo("liarspoker_must_roll"));
            Assert.That(rejectionAfterRoll, Is.Null);
        }
    }

    [TestCase("11")]
    [TestCase("0")]
    [TestCase("33")]
    public async Task Test_Bid_ShouldBeRefused_WhenItIsNotHigherThanTheCurrentOne(string bid)
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "33");
        await AcceptAsync();

        var rejection = await BidAsync(bid);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejection.MessageKey, Is.EqualTo("liarspoker_bid_too_low"));
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(2)));
        }
    }

    [Test]
    public async Task Test_Roll_ShouldBeRefused_WhenTheDieWasAlreadyRolledThisTurn()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();
        NextRolls("6");
        await RollAsync(LastTwoDice[..1], isHidden: false);

        var rejection = await RollAsync(LastTwoDice, isHidden: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(rejection.MessageKey, Is.EqualTo("liarspoker_roll_only_once"));
            Assert.That(_game.Dice.Select(die => die.Value), Is.EqualTo(ValuesAfterOneRoll));
        }
    }

    [Test]
    public async Task Test_Roll_ShouldBeRefused_WhenTheDieIsUnderACupNobodyLifted()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();

        var rejection = await RollAsync(FirstDie, isHidden: true);

        Assert.That(rejection.MessageKey, Is.EqualTo("liarspoker_roll_look_first"));
    }

    [Test]
    public async Task Test_Roll_ShouldShowWhatIsUnderTheCup_WhenADieIsRolledIntoIt()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();
        var couldSeeBefore = _game.CanSeeCup(Player(2));

        NextRolls("6");
        await RollAsync(LastTwoDice[..1], isHidden: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(couldSeeBefore, Is.False);
            Assert.That(_game.CanSeeCup(Player(2)), Is.True);
            Assert.That(_game.MustRoll, Is.False);
        }
    }

    [TestCase(new int[0])]
    [TestCase(new[] { 0 })]
    [TestCase(new[] { 6 })]
    [TestCase(new[] { 4, 4 })]
    public async Task Test_Roll_ShouldBeRefused_WhenTheSelectionIsNotOnTheBoard(int[] dice)
    {
        await StartAsync();

        var rejection = await RollAsync(dice, isHidden: true);

        Assert.That(rejection.MessageKey, Is.EqualTo("liarspoker_dice_invalid"));
    }

    [Test]
    public async Task Test_Hide_ShouldPutADieUnderTheCupWithoutRollingIt()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();

        await _game.HideAsync(Player(2).User, LastTwoDice);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Dice.Select(die => die.IsHidden), Is.All.True);
            Assert.That(_game.Dice.Select(die => die.Value), Is.EqualTo(OpeningValues));
        }
    }

    [Test]
    public async Task Test_Hide_ShouldBeRefused_AfterTheFirstRollOfTheTurn()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");
        await AcceptAsync();
        NextRolls("6");
        await RollAsync(LastTwoDice[..1], isHidden: false);

        var rejection = await _game.HideAsync(Player(2).User, LastTwoDice[1..]);

        Assert.That(rejection.MessageKey, Is.EqualTo("liarspoker_hide_too_late"));
    }

    [Test]
    public async Task Test_Moves_ShouldBeIgnored_WhenItIsNotThePlayersTurn()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");

        await _game.ChallengeAsync(Player(3).User);
        await _game.AcceptAsync(Player(1).User);
        await _game.AcceptAsync(User("spectator"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(LiarsPokerPhase.Deciding));
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(2)));
        }
    }

    [Test]
    public async Task Test_CanSeeCup_ShouldFollowWhoHoldsTheBoard()
    {
        await StartAsync();
        await OpenRoundAsync("11234", bid: "11");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CanSeeCup(Player(1)), Is.True, "they rolled the dice themselves");
            Assert.That(_game.CanSeeCup(Player(2)), Is.False);
            Assert.That(_game.CanSeeCup(null), Is.False, "the room never sees them");
        }

        await AcceptAsync();
        await _game.LookAsync(Player(2).User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CanSeeCup(Player(1)), Is.False, "the dice are no longer theirs");
            Assert.That(_game.CanSeeCup(Player(2)), Is.True);
        }
    }

    #endregion

    #region Challenges

    [TestCase("33124", "33", 2, TestName = "The dice are exactly what was announced")]
    [TestCase("33344", "33", 2, TestName = "The dice are worth more than what was announced")]
    [TestCase("33124", "335", 1, TestName = "The dice next to the combination are too low")]
    [TestCase("22145", "33", 1, TestName = "The combination is too low")]
    public async Task Test_Challenge_ShouldGiveThePointToWhoeverWasWrong(string dice, string bid, int expectedLoser)
    {
        await StartAsync();
        await OpenRoundAsync(dice, bid);

        await ChallengeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Players.Select(player => player.Points),
                Is.EqualTo(Enumerable.Range(1, 3).Select(number => number == expectedLoser ? 1 : 0)));
            Assert.That(_game.LastRound.Loser, Is.SameAs(Player(expectedLoser)));
            Assert.That(_game.LastRound.ActualHand, Is.SameAs(LiarsPokerHand.FromDice(dice.Select(die => die - '0'))));
            // The loser opens the next round, with every die to roll again.
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(expectedLoser)));
            Assert.That(_game.Phase, Is.EqualTo(LiarsPokerPhase.Opening));
            Assert.That(_game.RoundNumber, Is.EqualTo(2));
            Assert.That(_game.Dice.Select(die => die.Value), Is.All.Zero);
            Assert.That(_game.CurrentBid, Is.Null);
        }
    }

    [Test]
    public async Task Test_Challenge_ShouldLoseAgainstNothing_AsAnyHandIsWorthThat()
    {
        await StartAsync();
        await OpenRoundAsync("12346", bid: "0");

        await ChallengeAsync();

        Assert.That(Player(2).Points, Is.EqualTo(1));
    }

    [Test]
    public async Task Test_AcceptedFiveSixes_ShouldCostAPoint_WhenTheyAreNotRolledAgain()
    {
        await StartAsync();
        await OpenRoundAsync("66666", bid: "66666");
        // Five throws that keep their 6s: one, then one more, then nothing for three throws.
        NextRolls("61234" + "6123" + "123" + "123" + "123");

        await AcceptAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_rolls, Is.Empty);
            Assert.That(Player(2).Points, Is.EqualTo(1));
            Assert.That(_game.LastRound.IsLastStand, Is.True);
            Assert.That(_game.LastRound.ActualHand, Is.SameAs(LiarsPokerHand.FromDice(LastStandValues)));
        }
    }

    [Test]
    public async Task Test_AcceptedFiveSixes_ShouldCostNobodyAPoint_WhenTheyAreRolledAgain()
    {
        await StartAsync();
        await OpenRoundAsync("12346", bid: "66666");
        NextRolls("66123" + "666");

        await AcceptAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Players.Select(player => player.Points), Is.All.Zero);
            Assert.That(_game.LastRound.Loser, Is.Null);
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(2)));
            Assert.That(_game.RoundNumber, Is.EqualTo(2));
        }
    }

    #endregion

    #region Elimination

    [Test]
    public async Task Test_LosingTheLastPoint_ShouldEliminateThePlayer_AndLetTheNextOneOpen()
    {
        await StartAsync(maxPoints: 1);
        await OpenRoundAsync("33124", bid: "33");

        await ChallengeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(Player(2).IsEliminated, Is.True);
            Assert.That(_game.CurrentPlayer, Is.SameAs(Player(3)));
            Assert.That(_game.CanChangeDirection, Is.False, "two players are left");
        }

        await OpenRoundAsync("33124", bid: "33");
        Assert.That(_game.CurrentPlayer, Is.SameAs(Player(1)));
        await AcceptAsync();
        await BidAsync("44");
        Assert.That(_game.CurrentPlayer, Is.SameAs(Player(3)), "the board skips the eliminated player");
    }

    [Test]
    public async Task Test_Game_ShouldEnd_WhenASinglePlayerIsLeft()
    {
        var hasEnded = false;
        _game.GameEnded += () => hasEnded = true;
        await StartAsync(maxPoints: 1);
        await OpenRoundAsync("33124", bid: "33");
        await ChallengeAsync();
        await OpenRoundAsync("33124", bid: "44");

        await ChallengeAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(LiarsPokerPhase.Finished));
            Assert.That(hasEnded, Is.True);
            Assert.That(_game.CurrentPlayer, Is.Null);
            Assert.That(_game.Standings, Is.EqualTo(new[] { Player(1), Player(3), Player(2) }));
        }
    }

    [Test]
    public async Task Test_RequestSub_ShouldBeRefused_WhenThePlayerIsEliminated()
    {
        await StartAsync(maxPoints: 1);
        await _game.RequestSubAsync(Player(2).User);
        await OpenRoundAsync("33124", bid: "33");
        await ChallengeAsync();
        var isStillWaiting = Player(2).WantsSub;

        var (success, messageKey, _) = await _game.RequestSubAsync(Player(2).User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isStillWaiting, Is.False, "an eliminated seat is no longer up for grabs");
            Assert.That(success, Is.False);
            Assert.That(messageKey, Is.EqualTo("liarspoker_sub_not_a_player"));
        }
    }

    #endregion

    #region Announcement buttons

    [Test]
    public async Task Test_GetBidOptions_ShouldOfferNothing_OnlyToOpenARound()
    {
        await StartAsync();
        var openingOptions = _game.GetBidOptions();
        await OpenRoundAsync("11234", bid: "0");
        await AcceptAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(openingOptions[0], Is.SameAs(LiarsPokerHand.Nothing));
            Assert.That(_game.GetBidOptions(), Does.Not.Contain(LiarsPokerHand.Nothing));
            Assert.That(_game.GetBidOptions()[0], Is.SameAs(LiarsPokerHand.Parse("11")));
        }
    }

    [Test]
    public async Task Test_GetBidOptions_ShouldAddABetterDie_ToTheCurrentCombinationOnly()
    {
        await StartAsync();
        await OpenRoundAsync("33344", bid: "3335");
        await AcceptAsync();

        var options = _game.GetBidOptions().Select(hand => hand.ToToken()).ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(options.Take(4), Is.EqualTo(OptionsOverThreeThreesWithAFive));
            Assert.That(options, Does.Not.Contain("4445"));
            Assert.That(options[^1], Is.EqualTo("66666"));
        }
    }

    #endregion

    [Test]
    public async Task Test_RandomGames_ShouldAlwaysEndWithOneWinner([Values(2, 3, 5, 8)] int playerCount)
    {
        var configuration = Substitute.For<IConfiguration>();
        var random = new Random(playerCount);
        var game = new LiarsPokerGame(new RandomService(), _templatesManager, configuration) { Context = _context };
        for (var i = 1; i <= playerCount; i++)
        {
            await game.JoinAsync(User($"player{i}"));
        }

        await game.StartAsync(game.Players[0].User);
        var moves = 0;
        while (game.Phase != LiarsPokerPhase.Finished && moves++ < 5000)
        {
            await PlayRandomMoveAsync(game, random);
        }

        using (Assert.EnterMultipleScope())
        {
            Assert.That(game.Phase, Is.EqualTo(LiarsPokerPhase.Finished));
            Assert.That(game.Players.Count(player => !player.IsEliminated), Is.EqualTo(1));
            Assert.That(game.Standings, Is.EquivalentTo(game.Players));
            Assert.That(game.Standings[0].Points, Is.LessThan(game.MaxPoints));
        }
    }

    private static async Task PlayRandomMoveAsync(LiarsPokerGame game, Random random)
    {
        var user = game.CurrentPlayer.User;
        if (game.Phase == LiarsPokerPhase.Opening)
        {
            await game.RollAsync(user, AllDice, isHidden: random.Next(2) == 0);
        }
        else if (game.Phase == LiarsPokerPhase.Deciding)
        {
            if (random.Next(3) == 0)
            {
                await game.ChallengeAsync(user);
            }
            else
            {
                await game.AcceptAsync(user);
            }

            return;
        }
        else if (random.Next(2) == 0)
        {
            await game.LookAsync(user);
            await game.RollAsync(user, SecondDie, isHidden: random.Next(2) == 0);
        }

        var options = game.GetBidOptions();
        await game.BidAsync(user, options[random.Next(Math.Min(options.Count, 12))]);
    }
}
