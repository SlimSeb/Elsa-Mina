using ElsaMina.Commands.Games.LiarsPoker;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.IntegrationTests.Fixtures;
using NSubstitute;

namespace ElsaMina.IntegrationTests.Commands.Games.LiarsPoker;

/// <summary>
/// Pins what happens to a player who lets their turn run out: they are taken to accept the hand and
/// announce the next one up.
/// </summary>
[TestFixture]
public class LiarsPokerTurnTimerTest
{
    private static readonly int[] AllDice = [1, 2, 3, 4, 5];

    /// <summary>
    /// The turn a test lets run out. Long enough that the setup leading up to it always finishes first,
    /// even on a loaded CI runner, since any action taken while the clock ticks restarts it.
    /// </summary>
    private static readonly TimeSpan EXPIRING_TURN_TIMEOUT = TimeSpan.FromSeconds(2);

    private GameInteractionRecorder _recorder;
    private IRandomService _randomService;
    private LiarsPokerGame _game;

    [SetUp]
    public async Task SetUp()
    {
        _recorder = new GameInteractionRecorder();
        _randomService = Substitute.For<IRandomService>();
        _randomService.NextInt(1, 7).Returns(3);

        _game = new LiarsPokerGame(_randomService, _recorder.TemplatesManager, Substitute.For<IConfiguration>(),
            EXPIRING_TURN_TIMEOUT)
        {
            Context = _recorder.Context
        };
        foreach (var user in GameUsers.Players(3))
        {
            await _game.JoinAsync(user);
        }

        await _game.StartAsync(_game.Players[0].User);
    }

    [TearDown]
    public async Task TearDown() => await _game.CancelAsync();

    private async Task OpenRoundAsync(string bid)
    {
        await _game.RollAsync(_game.Players[0].User, AllDice, isHidden: true);
        await _game.BidAsync(_game.Players[0].User, LiarsPokerHand.Parse(bid));
    }

    [Test]
    public async Task Test_Timeout_ShouldRollTheDiceAndAnnounceNothing_WhenOpening()
    {
        await Wait.UntilAsync(() => _game.CurrentBid is not null, "the opening to be played");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CurrentBid.Player, Is.SameAs(_game.Players[0]));
            Assert.That(_game.CurrentBid.Hand, Is.SameAs(LiarsPokerHand.Nothing));
            Assert.That(_game.Dice.Select(die => die.Value), Is.All.EqualTo(3));
            Assert.That(_game.Dice.Select(die => die.IsHidden), Is.All.True);
        }
    }

    [Test]
    public async Task Test_Timeout_ShouldAnnounceTheNextHandUp_WhenThePlayerDoesNotAnswer()
    {
        await OpenRoundAsync(bid: "33");
        var opening = _game.CurrentBid;

        await Wait.UntilAsync(() => _game.CurrentBid != opening, "the answer to be played");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.CurrentBid.Player, Is.SameAs(_game.Players[1]));
            Assert.That(_game.CurrentBid.Hand, Is.SameAs(LiarsPokerHand.Parse("335")));
            Assert.That(_game.Players.Select(player => player.Points), Is.All.Zero);
        }
    }

    [Test]
    public async Task Test_Timeout_ShouldRollADieFirst_WhenThePlayerLookedUnderTheCup()
    {
        await OpenRoundAsync(bid: "33");
        var opening = _game.CurrentBid;
        await _game.AcceptAsync(_game.Players[1].User);
        await _game.LookAsync(_game.Players[1].User);
        _randomService.NextInt(1, 7).Returns(5);

        await Wait.UntilAsync(() => _game.CurrentBid != opening, "the announcement to be made");

        Assert.That(_game.Dice.Count(die => die.Value == 5), Is.EqualTo(1));
    }

    [Test]
    public async Task Test_Timeout_ShouldCallTheBluff_WhenNothingCanBeAnnouncedOverTheHand()
    {
        await OpenRoundAsync(bid: "66666");

        await Wait.UntilAsync(() => _game.LastRound is not null, "the hand to be revealed");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_game.LastRound.IsLastStand, Is.False);
            Assert.That(_game.LastRound.Loser, Is.SameAs(_game.Players[0]), "there were five 3s");
        }
    }

    [Test]
    public async Task Test_RacingAnswers_ShouldOnlyApplyTheFirstToTakeTheLock()
    {
        await OpenRoundAsync(bid: "66666");
        var receiver = _game.Players[1].User;

        await Task.WhenAll(_game.ChallengeAsync(receiver), _game.AcceptAsync(receiver));

        Assert.That(_game.Players.Sum(player => player.Points), Is.EqualTo(1));
    }
}
