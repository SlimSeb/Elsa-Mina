using System.Globalization;
using ElsaMina.Commands.Games.Tarot;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.Tarot;

[TestFixture]
public class TarotGameTest
{
    private static readonly string[] LOW_HEART_DISCARDS = ["2h", "3h", "4h", "5h", "6h", "7h"];
    private static readonly string[] DISCARDS_INCLUDING_KING = ["kh", "2h", "3h", "4h", "5h", "6h"];

    private IRandomService _randomService;
    private ITemplatesManager _templatesManager;
    private IConfiguration _configuration;
    private ITarotStatsService _statsService;
    private IContext _context;
    private TarotGame _game;

    [SetUp]
    public void SetUp()
    {
        _randomService = Substitute.For<IRandomService>(); // ShuffleInPlace is a no-op -> deterministic deal
        _templatesManager = Substitute.For<ITemplatesManager>();
        _configuration = Substitute.For<IConfiguration>();
        _statsService = Substitute.For<ITarotStatsService>();
        _context = Substitute.For<IContext>();

        _configuration.Name.Returns("ElsaMina");
        _configuration.Trigger.Returns("-");
        _context.RoomId.Returns("testroom");
        _context.Culture.Returns(CultureInfo.InvariantCulture);
        // Echo the resource key so the game log (built from GetString) is assertable in tests.
        _context.GetString(Arg.Any<string>()).Returns(callInfo => callInfo.Arg<string>());
        _context.GetString(Arg.Any<string>(), Arg.Any<object[]>()).Returns(callInfo => callInfo.ArgAt<string>(0));
        _templatesManager.GetTemplateAsync(Arg.Any<string>(), Arg.Any<object>())
            .Returns(Task.FromResult(string.Empty));

        _game = new TarotGame(_randomService, _templatesManager, _configuration, _statsService);
        _game.Context = _context;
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

    private async Task<IReadOnlyList<IUser>> JoinAndStartAsync(int count)
    {
        var users = Enumerable.Range(1, count).Select(index => User($"player{index}")).ToList();
        foreach (var user in users)
        {
            await _game.JoinAsync(user);
        }

        await _game.StartAsync(users[0]);
        return users;
    }

    private async Task BidInOrderAsync(params TarotBid[] bids)
    {
        foreach (var bid in bids)
        {
            await _game.BidAsync(_game.CurrentPlayer.User, bid);
        }
    }

    [TestCase(3, 24, 6)]
    [TestCase(4, 18, 6)]
    [TestCase(5, 15, 3)]
    public async Task Test_Start_ShouldDealCorrectHandAndDogSizes(int players, int handSize, int dogSize)
    {
        await JoinAndStartAsync(players);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Bidding));
            Assert.That(_game.Players, Has.Count.EqualTo(players));
            Assert.That(_game.Players.All(player => player.Hand.Count == handSize), Is.True);
            Assert.That(_game.Dog, Has.Count.EqualTo(dogSize));
        }
    }

    [Test]
    public async Task Test_Bidding_ShouldRedeal_WhenEveryonePasses()
    {
        await JoinAndStartAsync(4);

        await BidInOrderAsync(TarotBid.Pass, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsEnded, Is.False);
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Bidding));
            Assert.That(_game.Taker, Is.Null);
            Assert.That(_game.HighestBid, Is.EqualTo(TarotBid.Pass));
            Assert.That(_game.Players.All(player => !player.HasBid), Is.True);
            Assert.That(_game.Players.All(player => player.Hand.Count == 18), Is.True);
            Assert.That(_game.Dog, Has.Count.EqualTo(6));
        }

        Assert.That(_game.Log, Does.Contain("tarot_bidding_all_passed"));
    }

    #region Petit sec

    private static readonly TarotCard Petit = TarotCard.Trump(TarotCard.PETIT);
    private static readonly string[] RedealLog = ["tarot_petit_sec_redeal"];
    private static readonly string[] AllPassedThenRedealLog = ["tarot_bidding_all_passed", "tarot_petit_sec_redeal"];

    /// <summary>
    /// Rigs the deck shuffles: the n-th one applies the n-th arrangement to the unshuffled deck, the later
    /// ones leave it as it is. Unshuffled, the deck deals every seat but the last only suit cards, so moving
    /// the Petit into a seat's slice of the deck hands that seat the petit sec.
    /// </summary>
    private void RigDeckShuffles(params Action<IList<TarotCard>>[] arrangements)
    {
        var deckShuffles = 0;
        _randomService
            .When(service => service.ShuffleInPlace(Arg.Any<IList<TarotCard>>()))
            .Do(callInfo =>
            {
                var shuffle = deckShuffles++;
                if (shuffle < arrangements.Length)
                {
                    arrangements[shuffle](callInfo.Arg<IList<TarotCard>>());
                }
            });
    }

    private static Action<IList<TarotCard>> MoveTo(int deckIndex, TarotCard card) => deck =>
    {
        var cardIndex = deck.IndexOf(card);
        (deck[deckIndex], deck[cardIndex]) = (deck[cardIndex], deck[deckIndex]);
    };

    private static Action<IList<TarotCard>> Arrange(params Action<IList<TarotCard>>[] steps) => deck =>
    {
        foreach (var step in steps)
        {
            step(deck);
        }
    };

    private static readonly Action<IList<TarotCard>> LeaveUnshuffled = _ => { };

    private void AssertDeckShuffles(int count) =>
        _randomService.Received(count).ShuffleInPlace(Arg.Any<IList<TarotCard>>());

    [TestCase(3, 24, 6)]
    [TestCase(4, 18, 6)]
    [TestCase(5, 15, 3)]
    public async Task Test_Start_ShouldRedeal_WhenAPlayerIsDealtThePetitSec(int players, int handSize, int dogSize)
    {
        RigDeckShuffles(MoveTo(0, Petit));

        await JoinAndStartAsync(players);

        using (Assert.EnterMultipleScope())
        {
            AssertDeckShuffles(2);
            Assert.That(_game.Log, Is.EqualTo(RedealLog));
            Assert.That(_game.Players.Any(player => TarotRules.HasPetitSec(player.Hand)), Is.False);
            Assert.That(_game.Players.All(player => player.Hand.Count == handSize), Is.True);
            Assert.That(_game.Dog, Has.Count.EqualTo(dogSize));
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Bidding));
        }
    }

    [TestCase(0, "player1")]
    [TestCase(1, "player2")]
    [TestCase(2, "player3")]
    public async Task Test_Start_ShouldNameThePlayerDealtThePetitSec(int seatIndex, string expectedName)
    {
        RigDeckShuffles(MoveTo(seatIndex * 18, Petit));

        await JoinAndStartAsync(4);

        _context.Received(1).GetString("tarot_petit_sec_redeal",
            Arg.Is<object[]>(args => args.Length == 1 && (string)args[0] == expectedName));
    }

    [Test]
    public async Task Test_Start_ShouldKeepRedealing_WhileEachNewDealHasAPetitSec()
    {
        RigDeckShuffles(MoveTo(0, Petit), MoveTo(18, Petit), MoveTo(36, Petit));

        await JoinAndStartAsync(4);

        using (Assert.EnterMultipleScope())
        {
            AssertDeckShuffles(4);
            Assert.That(_game.Log, Is.EqualTo(Enumerable.Repeat("tarot_petit_sec_redeal", 3)));
            Assert.That(_game.Players.Any(player => TarotRules.HasPetitSec(player.Hand)), Is.False);
        }
    }

    [Test]
    public async Task Test_Start_ShouldDealEveryCardExactlyOnce_AfterARedeal()
    {
        RigDeckShuffles(MoveTo(0, Petit));

        await JoinAndStartAsync(4);

        var dealtCards = _game.Players.SelectMany(player => player.Hand).Concat(_game.Dog).ToList();
        Assert.That(dealtCards, Is.EquivalentTo(TarotConstants.BuildDeck()));
    }

    [Test]
    public async Task Test_Start_ShouldOpenAFreshBiddingRound_AfterARedeal()
    {
        RigDeckShuffles(MoveTo(0, Petit));

        var users = await JoinAndStartAsync(4);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CurrentPlayer.UserId, Is.EqualTo(users[0].UserId));
            Assert.That(_game.Players.All(player => !player.HasBid), Is.True);
            Assert.That(_game.HighestBid, Is.EqualTo(TarotBid.Pass));
            Assert.That(_game.Taker, Is.Null);
            Assert.That(_game.Players.All(player => player.CapturedPile.Count == 0), Is.True);
        }
    }

    [Test]
    public async Task Test_Start_ShouldNotRedeal_WhenTheExcuseProtectsThePetit()
    {
        RigDeckShuffles(Arrange(MoveTo(0, Petit), MoveTo(1, TarotCard.Excuse)));

        await JoinAndStartAsync(4);

        using (Assert.EnterMultipleScope())
        {
            AssertDeckShuffles(1);
            Assert.That(_game.Log, Is.Empty);
            Assert.That(_game.Players[0].Hand, Does.Contain(Petit).And.Contain(TarotCard.Excuse));
            Assert.That(_game.Players[0].Hand.Count(card => card.IsTrump), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Test_Start_ShouldNotRedeal_WhenThePetitComesWithOtherTrumps()
    {
        // Unshuffled, the last seat holds the Petit with trumps 2 to 16.
        await JoinAndStartAsync(4);

        using (Assert.EnterMultipleScope())
        {
            AssertDeckShuffles(1);
            Assert.That(_game.Log, Is.Empty);
            Assert.That(_game.Players[3].Hand, Does.Contain(Petit));
        }
    }

    [Test]
    public async Task Test_Start_ShouldNotRedeal_WhenThePetitIsInTheDog()
    {
        // Four hands of 18 cards: the dog starts at the 73rd card.
        RigDeckShuffles(MoveTo(72, Petit));

        await JoinAndStartAsync(4);

        using (Assert.EnterMultipleScope())
        {
            AssertDeckShuffles(1);
            Assert.That(_game.Log, Is.Empty);
            Assert.That(_game.Dog, Does.Contain(Petit));
        }
    }

    [Test]
    public async Task Test_Bidding_ShouldRedealAgain_WhenTheDealAfterEveryonePassedHasAPetitSec()
    {
        RigDeckShuffles(LeaveUnshuffled, MoveTo(0, Petit));
        await JoinAndStartAsync(4);

        await BidInOrderAsync(TarotBid.Pass, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        using (Assert.EnterMultipleScope())
        {
            AssertDeckShuffles(3);
            Assert.That(_game.Log, Is.EqualTo(AllPassedThenRedealLog));
            Assert.That(_game.Players.Any(player => TarotRules.HasPetitSec(player.Hand)), Is.False);
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Bidding));
        }
    }

    #endregion

    [Test]
    public async Task Test_Bidding_ShouldSetTakerAndEnterDiscard_WhenPetiteWins()
    {
        var users = await JoinAndStartAsync(4);

        await BidInOrderAsync(TarotBid.Petite, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Taker?.UserId, Is.EqualTo(users[0].UserId));
            Assert.That(_game.HighestBid, Is.EqualTo(TarotBid.Petite));
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Discard));
            Assert.That(_game.DogRevealed, Is.True);
            Assert.That(_game.Taker.Hand, Has.Count.EqualTo(24)); // 18 + 6 dog cards
        }
    }

    [Test]
    public async Task Test_GardeSans_ShouldSkipDiscardAndKeepDogForTaker()
    {
        await JoinAndStartAsync(4);

        await BidInOrderAsync(TarotBid.GardeSans, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Playing));
            Assert.That(_game.Taker.Hand, Has.Count.EqualTo(18));
            Assert.That(_game.Taker.CapturedPile, Has.Count.EqualTo(6)); // the dog
        }
    }

    [Test]
    public async Task Test_Discard_ShouldMoveCardsToCapturedPileAndStartPlaying()
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.Petite, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        // player1 holds all hearts after the deterministic deal; discard six low hearts.
        var discards = LOW_HEART_DISCARDS.Select(TarotCard.Parse).ToList();
        await _game.DiscardAsync(_game.Taker.User, discards);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Playing));
            Assert.That(_game.Taker.Hand, Has.Count.EqualTo(18));
            Assert.That(_game.Taker.CapturedPile, Has.Count.EqualTo(6));
        }
    }

    [Test]
    public async Task Test_Discard_ShouldBeRejected_WhenDiscardingForbiddenCards()
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.Petite, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        // Includes the king of hearts, which can never be discarded.
        var discards = DISCARDS_INCLUDING_KING.Select(TarotCard.Parse).ToList();
        await _game.DiscardAsync(_game.Taker.User, discards);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Discard));
            Assert.That(_game.Taker.Hand, Has.Count.EqualTo(24));
        }

        _context.Received().ReplyLocalizedMessage("tarot_discard_forbidden_card");
    }

    [Test]
    public async Task Test_DeclarePoignee_ShouldRecordDeclaration_ForPlayerWithManyTrumps()
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.GardeSans, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        // In the deterministic deal, players[3] is dealt 16 trumps -> a triple poignée.
        var poigneePlayer = _game.Players[3];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Playing));
            Assert.That(_game.GetDeclarablePoigneeTier(poigneePlayer), Is.EqualTo(3));
            Assert.That(_game.CanDeclarePoignee(poigneePlayer), Is.True);
        }

        await _game.DeclarePoigneeAsync(poigneePlayer.User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.DeclaredPoignees, Has.Count.EqualTo(1));
            Assert.That(_game.DeclaredPoignees[0].Player, Is.EqualTo(poigneePlayer));
            Assert.That(_game.DeclaredPoignees[0].Tier, Is.EqualTo(3));
            Assert.That(poigneePlayer.HasDeclaredPoignee, Is.True);
        }
    }

    [Test]
    public async Task Test_DeclareMisere_ShouldRecordMisereDAtout_ForPlayerWithNoTrumps()
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.GardeSans, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        // In the deterministic deal, players[1] is dealt only suit cards -> a misère d'atout (no trump).
        var miserePlayer = _game.Players[1];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Playing));
            Assert.That(_game.GetDeclarableMisereTypes(miserePlayer), Is.EqualTo(new[] { TarotMisereType.Trump }));
            Assert.That(_game.CanDeclareMisere(miserePlayer), Is.True);
        }

        await _game.DeclareMisereAsync(miserePlayer.User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.DeclaredMiseres, Has.Count.EqualTo(1));
            Assert.That(_game.DeclaredMiseres[0].Player, Is.EqualTo(miserePlayer));
            Assert.That(_game.DeclaredMiseres[0].Type, Is.EqualTo(TarotMisereType.Trump));
            Assert.That(miserePlayer.HasDeclaredMisere, Is.True);
        }
    }

    [Test]
    public async Task Test_DeclareMisere_ShouldBeRejected_ForPlayerHoldingTrumpsAndFaces()
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.GardeSans, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);

        // players[3] holds trumps and face cards -> no misère of either kind.
        var player = _game.Players[3];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.GetDeclarableMisereTypes(player), Is.Empty);
            Assert.That(_game.CanDeclareMisere(player), Is.False);
        }

        await _game.DeclareMisereAsync(player.User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.DeclaredMiseres, Is.Empty);
            Assert.That(player.HasDeclaredMisere, Is.False);
            _context.Received().ReplyLocalizedMessage("tarot_misere_none");
        }
    }

    #region Slam announcement

    /// <summary>
    /// Opens the play with player1 as the garde sans taker: no dog to discard, and the taker leads.
    /// </summary>
    private async Task StartPlayWithTakerAsync()
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.GardeSans, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);
    }

    private TarotPlayer FirstDefender => _game.Players.First(player => !player.IsTaker);

    private async Task PlayFirstCardAsync() =>
        await _game.PlayAsync(_game.CurrentPlayer.User, _game.GetLegalMoves(_game.CurrentPlayer).First());

    /// <summary>
    /// Opens the play like <see cref="StartPlayWithTakerAsync"/>, with the Monde in the taker's hand: played
    /// out card by card, the taker then wins a trick (trumping the first club led) and the defenders the
    /// others, so neither side makes a slam.
    /// </summary>
    private async Task StartPlayWhereNoSideMakesASlamAsync()
    {
        RigDeckShuffles(MoveTo(0, TarotCard.Trump(TarotCard.MONDE)));
        await StartPlayWithTakerAsync();
    }

    /// <summary>
    /// Plays the deal to its end, each player playing their first legal card.
    /// </summary>
    private async Task PlayOutAsync()
    {
        while (_game.Phase == TarotPhase.Playing)
        {
            await PlayFirstCardAsync();
        }
    }

    [Test]
    public async Task Test_AnnounceSlam_ShouldBeAllowedForTaker_BeforeFirstCard()
    {
        await StartPlayWithTakerAsync();

        var taker = _game.Taker;
        Assert.That(_game.CanAnnounceSlam(taker), Is.True);

        await _game.AnnounceSlamAsync(taker.User, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.SlamAnnounced, Is.True);
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.Log[^1], Is.EqualTo("tarot_slam_announced"));
            _context.Received(1).GetString("tarot_slam_announced",
                Arg.Is<object[]>(args => args.Length == 1 && (string)args[0] == taker.Name));
        }
    }

    [Test]
    public async Task Test_AnnounceSlam_ShouldOnlyAskForConfirmation_WhenNotConfirmed()
    {
        await StartPlayWithTakerAsync();
        var logBefore = _game.Log.ToList();

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.True);
            Assert.That(_game.SlamAnnounced, Is.False);
            Assert.That(_game.CanAnnounceSlam(_game.Taker), Is.True);
            Assert.That(_game.Log, Is.EqualTo(logBefore));
            _context.DidNotReceive().ReplyLocalizedMessage(Arg.Any<string>(), Arg.Any<object[]>());
        }
    }

    [Test]
    public async Task Test_AnnounceSlam_ShouldKeepAskingForConfirmation_WhenRequestedTwice()
    {
        await StartPlayWithTakerAsync();

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.True);
            Assert.That(_game.SlamAnnounced, Is.False);
        }
    }

    [Test]
    public async Task Test_AnnounceSlam_ShouldAnnounce_WhenTheTakerConfirms()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.SlamAnnounced, Is.True);
            Assert.That(_game.Log.Count(entry => entry == "tarot_slam_announced"), Is.EqualTo(1));
        }
    }

    [Test]
    public async Task Test_AnnounceSlam_ShouldNotReopenTheConfirmation_OnceAnnounced()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.CanAnnounceSlam(_game.Taker), Is.False);
            Assert.That(_game.Log.Count(entry => entry == "tarot_slam_announced"), Is.EqualTo(1));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Test_AnnounceSlam_ShouldBeIgnored_WhileBidding(bool confirmed)
    {
        await JoinAndStartAsync(4);

        await _game.AnnounceSlamAsync(_game.CurrentPlayer.User, confirmed);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.SlamAnnounced, Is.False);
            _context.DidNotReceive().ReplyLocalizedMessage(Arg.Any<string>(), Arg.Any<object[]>());
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Test_AnnounceSlam_ShouldBeIgnored_WhileTheTakerDiscards(bool confirmed)
    {
        await JoinAndStartAsync(4);
        await BidInOrderAsync(TarotBid.Petite, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);
        Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Discard));

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.SlamAnnounced, Is.False);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Test_AnnounceSlam_ShouldBeIgnored_OnceTheFirstCardIsPlayed(bool confirmed)
    {
        await StartPlayWithTakerAsync();
        await PlayFirstCardAsync();

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.SlamAnnounced, Is.False);
            Assert.That(_game.CanAnnounceSlam(_game.Taker), Is.False);
        }
    }

    /// <summary>
    /// The warning only holds until the play starts: a taker who plays a card instead of answering it can
    /// no longer announce the slam.
    /// </summary>
    [Test]
    public async Task Test_AnnounceSlam_ShouldCloseTheConfirmation_WhenTheFirstCardIsPlayedInstead()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        await PlayFirstCardAsync();
        var isConfirmingAfterTheCard = _game.IsConfirmingSlam;
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isConfirmingAfterTheCard, Is.False);
            Assert.That(_game.SlamAnnounced, Is.False);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task Test_AnnounceSlam_ShouldBeRejected_ForNonTaker(bool confirmed)
    {
        await StartPlayWithTakerAsync();

        await _game.AnnounceSlamAsync(FirstDefender.User, confirmed);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.SlamAnnounced, Is.False);
            Assert.That(_game.IsConfirmingSlam, Is.False);
            _context.Received(1).ReplyLocalizedMessage("tarot_slam_taker_only");
        }
    }

    [Test]
    public async Task Test_AnnounceSlam_ShouldBeRejected_WhenADefenderConfirmsTheTakersRequest()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        await _game.AnnounceSlamAsync(FirstDefender.User, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.SlamAnnounced, Is.False);
            Assert.That(_game.IsConfirmingSlam, Is.True);
            _context.Received(1).ReplyLocalizedMessage("tarot_slam_taker_only");
        }
    }

    [Test]
    public async Task Test_CancelSlam_ShouldWithdrawTheConfirmation_WithoutAnnouncing()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);
        var logBefore = _game.Log.ToList();

        await _game.CancelSlamAsync(_game.Taker.User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.False);
            Assert.That(_game.SlamAnnounced, Is.False);
            Assert.That(_game.CanAnnounceSlam(_game.Taker), Is.True);
            Assert.That(_game.Log, Is.EqualTo(logBefore));
        }
    }

    [Test]
    public async Task Test_CancelSlam_ShouldLetTheTakerAskAgain()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);
        await _game.CancelSlamAsync(_game.Taker.User);

        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);
        var isConfirmingAgain = _game.IsConfirmingSlam;
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(isConfirmingAgain, Is.True);
            Assert.That(_game.SlamAnnounced, Is.True);
        }
    }

    [Test]
    public async Task Test_CancelSlam_ShouldBeIgnored_WhenADefenderCancels()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        await _game.CancelSlamAsync(FirstDefender.User);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.IsConfirmingSlam, Is.True);
            _context.DidNotReceive().ReplyLocalizedMessage(Arg.Any<string>(), Arg.Any<object[]>());
        }
    }

    [Test]
    public async Task Test_CancelSlam_ShouldNotAffectAnAnnouncedSlam()
    {
        await StartPlayWithTakerAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        await _game.CancelSlamAsync(_game.Taker.User);

        Assert.That(_game.SlamAnnounced, Is.True);
    }

    /// <summary>
    /// The point of the confirmation: a click on the slam button that is never confirmed costs nothing.
    /// </summary>
    [Test]
    public async Task Test_Score_ShouldIgnoreASlamThatWasNeverConfirmed()
    {
        await StartPlayWhereNoSideMakesASlamAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);

        await PlayOutAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Finished));
            Assert.That(_game.ScoreResult.SlamWinnerSide, Is.Zero);
            Assert.That(_game.ScoreResult.SlamAnnounced, Is.False);
            Assert.That(_game.ScoreResult.SlamHalfPoints, Is.Zero);
        }
    }

    [Test]
    public async Task Test_Score_ShouldChargeTheTakerSide_WhenAConfirmedSlamFails()
    {
        await StartPlayWhereNoSideMakesASlamAsync();
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: false);
        await _game.AnnounceSlamAsync(_game.Taker.User, confirmed: true);

        await PlayOutAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Finished));
            Assert.That(_game.ScoreResult.SlamWinnerSide, Is.Zero);
            Assert.That(_game.ScoreResult.SlamAnnounced, Is.True);
            Assert.That(_game.ScoreResult.SlamHalfPoints, Is.EqualTo(-TarotConstants.SLAM_FAILED_HALF_POINTS));
        }
    }

    #endregion

    [Test]
    public async Task Test_RequestSub_ShouldFail_WhenInLobby()
    {
        await _game.JoinAsync(User("player1"));

        var (success, messageKey, _) = await _game.RequestSubAsync(User("player1"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.False);
            Assert.That(messageKey, Is.EqualTo("tarot_sub_not_active"));
        }
    }

    [Test]
    public async Task Test_Cancel_ShouldRenderCancelledPanel_WhenInLobby()
    {
        await _game.BeginJoinPhaseAsync();
        await _game.JoinAsync(User("player1"));
        _templatesManager.ClearReceivedCalls();
        _context.ClearReceivedCalls();

        await _game.CancelAsync();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.Phase, Is.EqualTo(TarotPhase.Finished));
            await _templatesManager.Received(1)
                .GetTemplateAsync("Games/Tarot/TarotCancelled", Arg.Any<object>());
            _context.Received(1).SendUpdatableHtml($"tarot-{_game.GameId}", Arg.Any<string>(), true);
        }
    }

    [Test]
    public async Task Test_Cancel_ShouldNotRenderCancelledPanel_WhenAlreadyPlaying()
    {
        await JoinAndStartAsync(4);
        _templatesManager.ClearReceivedCalls();

        await _game.CancelAsync();

        await _templatesManager.DidNotReceive()
            .GetTemplateAsync("Games/Tarot/TarotCancelled", Arg.Any<object>());
    }

    [Test]
    public async Task Test_RequestSub_ShouldFail_WhenNotAPlayer()
    {
        await JoinAndStartAsync(4);

        var (success, messageKey, _) = await _game.RequestSubAsync(User("stranger"));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.False);
            Assert.That(messageKey, Is.EqualTo("tarot_sub_not_a_player"));
        }
    }

    [Test]
    public async Task Test_RequestSub_ShouldMarkPlayer_WhenPlayerRequests()
    {
        var users = await JoinAndStartAsync(4);

        var (success, _, _) = await _game.RequestSubAsync(users[1]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.True);
            Assert.That(_game.Players.Single(player => player.UserId == users[1].UserId).WantsSub, Is.True);
        }
    }

    [Test]
    public async Task Test_RequestSub_ShouldToggleOff_WhenRequestedTwice()
    {
        var users = await JoinAndStartAsync(4);

        await _game.RequestSubAsync(users[1]);
        await _game.RequestSubAsync(users[1]);

        Assert.That(_game.Players.Single(player => player.UserId == users[1].UserId).WantsSub, Is.False);
    }

    [Test]
    public async Task Test_AcceptSub_ShouldReplacePlayerAndKeepHand()
    {
        var users = await JoinAndStartAsync(4);
        var leaving = _game.Players[1];
        var handBefore = leaving.Hand.ToList();
        await _game.RequestSubAsync(users[1]);

        var newUser = User("substitute");
        var (success, _, _) = await _game.AcceptSubAsync(newUser, users[1].UserId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.True);
            Assert.That(_game.Players[1].UserId, Is.EqualTo("substitute"));
            Assert.That(_game.Players[1].WantsSub, Is.False);
            Assert.That(_game.Players[1].Hand, Is.EquivalentTo(handBefore));
            Assert.That(_game.Players.Any(player => player.UserId == users[1].UserId), Is.False);
        }
    }

    [Test]
    public async Task Test_AcceptSub_ShouldFail_WhenAlreadyPlayer()
    {
        var users = await JoinAndStartAsync(4);
        await _game.RequestSubAsync(users[1]);

        var (success, messageKey, _) = await _game.AcceptSubAsync(users[0], users[1].UserId);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.False);
            Assert.That(messageKey, Is.EqualTo("tarot_sub_already_player"));
        }
    }

    [Test]
    public async Task Test_AcceptSub_ShouldFail_WhenNonePending()
    {
        await JoinAndStartAsync(4);

        var (success, messageKey, _) = await _game.AcceptSubAsync(User("substitute"), null);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(success, Is.False);
            Assert.That(messageKey, Is.EqualTo("tarot_sub_none_pending"));
        }
    }

    [Test]
    public void Test_GetLegalMoves_ShouldReturnWholeHand_WhenLeading()
    {
        var hand = new[] { Card("3h"), Card("10s") };
        var player = MakePlayerWithHand(hand);

        Assert.That(_game.GetLegalMoves(player), Is.EquivalentTo(hand));
    }

    [Test]
    public void Test_GetLegalMoves_ShouldForceFollowingSuit()
    {
        LeadTrickWith("a", Card("5h"));
        var player = MakePlayerWithHand([Card("3h"), Card("10s"), Card("t5")]);

        Assert.That(_game.GetLegalMoves(player), Is.EquivalentTo([Card("3h")]));
    }

    [Test]
    public void Test_GetLegalMoves_ShouldForceTrumping_WhenNoLeadSuit()
    {
        LeadTrickWith("a", Card("5h"));
        var player = MakePlayerWithHand([Card("10s"), Card("t5"), Card("t8")]);

        Assert.That(_game.GetLegalMoves(player), Is.EquivalentTo([Card("t5"), Card("t8")]));
    }

    [Test]
    public void Test_GetLegalMoves_ShouldForceOvertrumping_WhenAble()
    {
        LeadTrickWith("a", Card("5h"));
        _game.CurrentTrick.Add(MakePlayerWithHand([]), Card("t10"));
        var player = MakePlayerWithHand([Card("t5"), Card("t12"), Card("3s")]);

        Assert.That(_game.GetLegalMoves(player), Is.EquivalentTo([Card("t12")]));
    }

    [Test]
    public void Test_GetLegalMoves_ShouldAllowAnyTrump_WhenCannotOvertrump()
    {
        LeadTrickWith("a", Card("5h"));
        _game.CurrentTrick.Add(MakePlayerWithHand([]), Card("t10"));
        var player = MakePlayerWithHand([Card("t5"), Card("t8"), Card("3s")]);

        Assert.That(_game.GetLegalMoves(player), Is.EquivalentTo([Card("t5"), Card("t8")]));
    }

    [Test]
    public void Test_GetLegalMoves_ShouldAlwaysAllowTheExcuse()
    {
        LeadTrickWith("a", Card("5h"));
        var player = MakePlayerWithHand([Card("3h"), Card("exc")]);

        Assert.That(_game.GetLegalMoves(player), Does.Contain(Card("exc")));
    }

    [Test]
    public async Task Test_GetLegalMoves_ShouldForbidLeadingTheCalledSuit_OnFirstTrick_WhenFivePlayers()
    {
        // Deterministic deal: player1 is dealt every heart, the king of hearts included, plus the only
        // spade in their hand. They take, then call the king of spades.
        await DriveFivePlayerGameToPlayAsync("ks");
        var leader = _game.CurrentPlayer;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(leader.UserId, Is.EqualTo("player1"));
            Assert.That(_game.TrickNumber, Is.EqualTo(1));
            Assert.That(_game.CalledKing, Is.EqualTo(Card("ks")));
            // The single spade is the called suit and cannot be led on the first trick.
            Assert.That(_game.GetLegalMoves(leader), Does.Not.Contain(Card("1s")));
            Assert.That(_game.GetLegalMoves(leader), Does.Contain(Card("kh")));
            Assert.That(_game.GetLegalMoves(leader), Does.Contain(Card("exc")));
        }
    }

    [Test]
    public async Task Test_GetLegalMoves_ShouldAllowLeadingTheCalledCardItself_OnFirstTrick_WhenFivePlayers()
    {
        // Player1 takes while holding the king of hearts and calls it: leading the called suit is then
        // only allowed by playing that exact card.
        await DriveFivePlayerGameToPlayAsync("kh");
        var leader = _game.CurrentPlayer;

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CalledKing, Is.EqualTo(Card("kh")));
            Assert.That(_game.GetLegalMoves(leader), Does.Contain(Card("kh")));
            Assert.That(_game.GetLegalMoves(leader), Does.Not.Contain(Card("5h")));
            Assert.That(_game.GetLegalMoves(leader), Does.Contain(Card("1s")));
        }
    }

    /// <summary>
    /// Drives a five-player game (no shuffle, so the deal is deterministic) through bidding, the king
    /// call and the discard so that play begins with player1 leading the first trick.
    /// </summary>
    private async Task DriveFivePlayerGameToPlayAsync(string calledKingToken)
    {
        await JoinAndStartAsync(5);
        await BidInOrderAsync(TarotBid.Petite, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass);
        await _game.CallKingAsync(_game.Taker.User, Card(calledKingToken));
        await _game.DiscardAsync(_game.Taker.User, [Card("2h"), Card("3h"), Card("4h")]);
    }

    private static TarotCard Card(string token) => TarotCard.Parse(token);

    private static TarotPlayer MakePlayerWithHand(IEnumerable<TarotCard> cards)
    {
        var player = new TarotPlayer(User("x"));
        player.Hand.AddRange(cards);
        return player;
    }

    private void LeadTrickWith(string playerId, TarotCard card)
    {
        _game.CurrentTrick.Add(new TarotPlayer(User(playerId)), card);
    }
}
