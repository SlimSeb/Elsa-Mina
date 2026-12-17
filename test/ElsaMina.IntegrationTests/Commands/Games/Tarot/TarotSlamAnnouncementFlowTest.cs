using ElsaMina.Commands.Games.Tarot;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.IntegrationTests.Fixtures;
using NSubstitute;

namespace ElsaMina.IntegrationTests.Commands.Games.Tarot;

/// <summary>
/// Pins what each step of a slam announcement shows, and to whom. Asking for the confirmation and
/// cancelling it concern the taker alone, so they only redraw the taker's page; nothing is public until
/// the taker confirms.
/// </summary>
[TestFixture]
public class TarotSlamAnnouncementFlowTest
{
    private static readonly string[] TakerPageOnly = ["page player1 tarot-#"];

    private static readonly string[] EveryPlayersPage =
    [
        "page player1 tarot-#",
        "page player2 tarot-#",
        "page player3 tarot-#",
        "page player4 tarot-#"
    ];

    private static readonly string[] TakerOnlyReply = ["reply tarot_slam_taker_only"];

    private GameInteractionRecorder _recorder;
    private IRandomService _randomService;
    private IConfiguration _configuration;
    private ITarotStatsService _statsService;
    private TarotGame _game;
    private IReadOnlyList<IUser> _users;

    [SetUp]
    public void SetUp()
    {
        _recorder = new GameInteractionRecorder();
        _randomService = Substitute.For<IRandomService>();
        _configuration = Substitute.For<IConfiguration>();
        _statsService = Substitute.For<ITarotStatsService>();

        _configuration.Name.Returns("ElsaMina");
        _configuration.Trigger.Returns("-");

        _game = new TarotGame(_randomService, _recorder.TemplatesManager, _configuration, _statsService);
        _game.Context = _recorder.Context;
        _recorder.MaskGameId("tarot", _game.GameId);
    }

    [TearDown]
    public async Task TearDown() => await _game.CancelAsync();

    private IUser Taker => _users[0];

    private IUser Defender => _users[1];

    [Test]
    public async Task Test_Request_ShouldOnlyRedrawTheTakersPage()
    {
        await StartPlayAsync();

        await _game.AnnounceSlamAsync(Taker, confirmed: false);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_recorder.EntriesOfKind("page"), Is.EqualTo(TakerPageOnly));
            Assert.That(_recorder.PanelTrace(), Is.Empty);
            Assert.That(_recorder.EntriesOfKind("reply"), Is.Empty);
            Assert.That(_recorder.EntriesOfKind("say"), Is.Empty);
        }
    }

    [Test]
    public async Task Test_Confirm_ShouldShowTheAnnouncementToEveryone()
    {
        await StartPlayAsync();
        await _game.AnnounceSlamAsync(Taker, confirmed: false);
        _recorder.Clear();

        await _game.AnnounceSlamAsync(Taker, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_recorder.EntriesOfKind("page"), Is.EqualTo(EveryPlayersPage));
            Assert.That(_recorder.PanelTrace(), Does.Contain("tarot-# update"));
            Assert.That(_recorder.PanelTrace(), Does.Contain("tarot-#-log update"));
            Assert.That(_game.Log[^1], Is.EqualTo("tarot_slam_announced"));
        }
    }

    [Test]
    public async Task Test_Cancel_ShouldOnlyRedrawTheTakersPage()
    {
        await StartPlayAsync();
        await _game.AnnounceSlamAsync(Taker, confirmed: false);
        _recorder.Clear();

        await _game.CancelSlamAsync(Taker);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(_recorder.EntriesOfKind("page"), Is.EqualTo(TakerPageOnly));
            Assert.That(_recorder.PanelTrace(), Is.Empty);
        }
    }

    [Test]
    public async Task Test_Cancel_ShouldDoNothing_WhenNoConfirmationIsPending()
    {
        await StartPlayAsync();

        await _game.CancelSlamAsync(Taker);

        Assert.That(_recorder.Entries, Is.Empty);
    }

    [Test]
    public async Task Test_Request_ShouldOnlyReply_WhenSentByADefender()
    {
        await StartPlayAsync();

        await _game.AnnounceSlamAsync(Defender, confirmed: false);

        Assert.That(_recorder.Entries, Is.EqualTo(TakerOnlyReply));
    }

    [Test]
    public async Task Test_Request_ShouldDoNothing_OnceTheFirstCardIsPlayed()
    {
        await StartPlayAsync();
        await _game.PlayAsync(Taker, _game.GetLegalMoves(_game.Taker).First());
        _recorder.Clear();

        await _game.AnnounceSlamAsync(Taker, confirmed: false);
        await _game.AnnounceSlamAsync(Taker, confirmed: true);

        Assert.That(_recorder.Entries, Is.Empty);
    }

    /// <summary>
    /// The confirmation belongs to the taker's seat: once the taker is replaced, only the substitute may
    /// answer it.
    /// </summary>
    [Test]
    public async Task Test_Confirmation_ShouldPassToTheSubstitute_WhenTheTakerIsReplaced()
    {
        await StartPlayAsync();
        await _game.AnnounceSlamAsync(Taker, confirmed: false);
        await _game.RequestSubAsync(Taker);
        var substitute = GameUsers.User("substitute");
        var (accepted, _, _) = await _game.AcceptSubAsync(substitute, "player1");
        _recorder.Clear();

        await _game.AnnounceSlamAsync(Taker, confirmed: true);
        var announcedByTheFormerTaker = _game.SlamAnnounced;
        var stillConfirming = _game.IsConfirmingSlam;
        await _game.AnnounceSlamAsync(substitute, confirmed: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(accepted, Is.True);
            Assert.That(announcedByTheFormerTaker, Is.False);
            Assert.That(stillConfirming, Is.True);
            Assert.That(_recorder.EntriesOfKind("reply"), Is.EqualTo(TakerOnlyReply));
            Assert.That(_game.SlamAnnounced, Is.True);
        }
    }

    /// <summary>
    /// Deals the unshuffled deck to four players and makes player1 the garde sans taker, then forgets
    /// everything recorded so far.
    /// </summary>
    private async Task StartPlayAsync()
    {
        _users = GameUsers.Players(4);
        foreach (var user in _users)
        {
            await _game.JoinAsync(user);
        }

        await _game.StartAsync(_users[0]);
        foreach (var bid in new[] { TarotBid.GardeSans, TarotBid.Pass, TarotBid.Pass, TarotBid.Pass })
        {
            await _game.BidAsync(_game.CurrentPlayer.User, bid);
        }

        Assert.That(_game.Taker.UserId, Is.EqualTo("player1"));
        _recorder.Clear();
    }
}
