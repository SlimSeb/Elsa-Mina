using ElsaMina.Commands.Games.Tarot;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.UnitTests.Core.Services.Templates;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.Tarot;

/// <summary>
/// Renders the real Tarot hand template at the start of play, to check the two steps of a slam
/// announcement: the plain button first, then a warning with the confirm and cancel buttons, shown to
/// the taker only.
/// </summary>
[TestFixture]
public class TarotHandTemplateTest : TemplateTestBase
{
    private const string SLAM_BUTTON = "value=\"/w ElsaMina, -tarotchelem testroom,\"";
    private const string CONFIRM_BUTTON = "value=\"/w ElsaMina, -tarotchelem testroom, confirm\"";
    private const string CANCEL_BUTTON = "value=\"/w ElsaMina, -tarotchelem testroom, cancel\"";
    private const string POIGNEE_BUTTON = "value=\"/w ElsaMina, -tarotpoignee testroom,\"";
    private const string MISERE_BUTTON = "value=\"/w ElsaMina, -tarotmisere testroom,\"";

    private ITarotGame _game;
    private TarotPlayer _taker;
    private TarotPlayer _defender;

    [SetUp]
    public void SetUp()
    {
        _taker = new TarotPlayer(User("taker")) { IsTaker = true };
        _defender = new TarotPlayer(User("defender"));

        _game = Substitute.For<ITarotGame>();
        _game.Phase.Returns(TarotPhase.Playing);
        _game.PlayerCount.Returns(4);
        _game.CurrentPlayer.Returns(_taker);
        _game.Taker.Returns(_taker);
        _game.CanAnnounceSlam(_taker).Returns(true);
        _game.GetDeclarableMisereTypes(Arg.Any<TarotPlayer>()).Returns([]);
    }

    private static IUser User(string id)
    {
        var user = Substitute.For<IUser>();
        user.UserId.Returns(id);
        user.Name.Returns(id);
        return user;
    }

    private Task<string> RenderAsync(TarotPlayer viewer) => RenderAsync("Games/Tarot/TarotHand",
        new TarotViewModel
        {
            Culture = Culture,
            BotName = "ElsaMina",
            Trigger = "-",
            RoomId = "testroom",
            Game = _game,
            Viewer = viewer,
            ViewerHand = viewer.Hand,
            ViewerLegalMoves = viewer.Hand
        });

    [Test]
    public async Task Test_Render_ShouldShowTheSlamButtonAlone_WhenNotConfirming()
    {
        var html = await RenderAsync(_taker);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain(SLAM_BUTTON));
            Assert.That(html, Does.Contain("tarot_announce_slam_button"));
            Assert.That(html, Does.Not.Contain("tarot_slam_confirm_warning"));
            Assert.That(html, Does.Not.Contain(CONFIRM_BUTTON));
            Assert.That(html, Does.Not.Contain(CANCEL_BUTTON));
        }
    }

    [Test]
    public async Task Test_Render_ShouldReplaceTheSlamButtonWithTheWarning_WhenConfirming()
    {
        _game.IsConfirmingSlam.Returns(true);

        var html = await RenderAsync(_taker);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("tarot_slam_confirm_title"));
            Assert.That(html, Does.Contain("tarot_slam_confirm_warning"));
            Assert.That(html, Does.Contain(CONFIRM_BUTTON));
            Assert.That(html, Does.Contain("tarot_slam_confirm_button"));
            Assert.That(html, Does.Contain(CANCEL_BUTTON));
            Assert.That(html, Does.Contain("tarot_slam_cancel_button"));
            Assert.That(html, Does.Not.Contain(SLAM_BUTTON));
            Assert.That(html, Does.Not.Contain("tarot_announce_slam_button"));
        }
    }

    [Test]
    public async Task Test_Render_ShouldShowTheWarningAboveTheCards()
    {
        _game.IsConfirmingSlam.Returns(true);
        var card = TarotCard.Parse("2h");
        _taker.Hand.Add(card);

        var html = await RenderAsync(_taker);

        var cardButtonIndex = html.IndexOf($"-tp testroom, {card.ToToken()}\"", StringComparison.Ordinal);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cardButtonIndex, Is.Not.Negative, "the card is playable");
            Assert.That(html.IndexOf("tarot_slam_confirm_warning", StringComparison.Ordinal),
                Is.Not.Negative.And.LessThan(cardButtonIndex));
        }
    }

    /// <summary>
    /// The confirmation is held by the game, not by a player: a defender's page must never show it.
    /// </summary>
    [Test]
    public async Task Test_Render_ShouldShowNoSlamControl_ToADefender_EvenWhileTheTakerConfirms()
    {
        _game.IsConfirmingSlam.Returns(true);

        var html = await RenderAsync(_defender);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Not.Contain("tarot_slam_confirm_warning"));
            Assert.That(html, Does.Not.Contain(CONFIRM_BUTTON));
            Assert.That(html, Does.Not.Contain(SLAM_BUTTON));
        }
    }

    [TestCase(TarotPhase.Bidding)]
    [TestCase(TarotPhase.KingCall)]
    [TestCase(TarotPhase.Discard)]
    public async Task Test_Render_ShouldShowNoSlamControl_BeforeThePlay(TarotPhase phase)
    {
        _game.Phase.Returns(phase);
        _game.IsConfirmingSlam.Returns(true);

        var html = await RenderAsync(_taker);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Not.Contain("tarot_slam_confirm_warning"));
            Assert.That(html, Does.Not.Contain(SLAM_BUTTON));
        }
    }

    [Test]
    public async Task Test_Render_ShouldShowNoSlamControl_OnceASlamCanNoLongerBeAnnounced()
    {
        _game.CanAnnounceSlam(_taker).Returns(false);

        var html = await RenderAsync(_taker);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Not.Contain("tarot_slam_confirm_warning"));
            Assert.That(html, Does.Not.Contain(SLAM_BUTTON));
        }
    }

    [Test]
    public async Task Test_Render_ShouldKeepTheOtherDeclarations_WhileConfirming()
    {
        _game.IsConfirmingSlam.Returns(true);
        _game.CanDeclarePoignee(_taker).Returns(true);
        _game.GetDeclarablePoigneeTier(_taker).Returns(1);
        _game.CanDeclareMisere(_taker).Returns(true);
        _game.GetDeclarableMisereTypes(_taker).Returns([TarotMisereType.Head]);

        var html = await RenderAsync(_taker);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain("tarot_slam_confirm_warning"));
            Assert.That(html, Does.Contain(POIGNEE_BUTTON));
            Assert.That(html, Does.Contain(MISERE_BUTTON));
            Assert.That(html, Does.Not.Contain(SLAM_BUTTON));
        }
    }
}
