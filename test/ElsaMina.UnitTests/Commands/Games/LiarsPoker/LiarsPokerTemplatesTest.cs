using System.Net;
using ElsaMina.Commands.Games.LiarsPoker;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using ElsaMina.UnitTests.Core.Services.Templates;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Games.LiarsPoker;

/// <summary>
/// Renders the real templates of a game in progress. The dice under the cup are the whole point of the
/// game: they may only ever reach the page of a player who is allowed to know them.
/// </summary>
[TestFixture]
public class LiarsPokerTemplatesTest : TemplateTestBase
{
    private const int HIDDEN_VALUE = 6;
    private const int OPEN_VALUE = 2;

    private static readonly int[] HiddenDice = [1, 2, 3];
    private static readonly int[] OpenDice = [4, 5];
    private static readonly string HiddenSymbol = LiarsPokerDie.Symbol(HIDDEN_VALUE);
    private static readonly string OpenSymbol = LiarsPokerDie.Symbol(OPEN_VALUE);

    private IRandomService _randomService;
    private LiarsPokerGame _game;

    [SetUp]
    public async Task SetUp()
    {
        _randomService = Substitute.For<IRandomService>();
        var context = Substitute.For<IContext>();
        context.GetString(Arg.Any<string>(), Arg.Any<object[]>()).Returns(callInfo => callInfo.ArgAt<string>(0));
        var templatesManager = Substitute.For<ITemplatesManager>();
        templatesManager.GetTemplateAsync(Arg.Any<string>(), Arg.Any<object>()).Returns(string.Empty);
        _game = new LiarsPokerGame(_randomService, templatesManager, Substitute.For<IConfiguration>())
        {
            Context = context
        };

        foreach (var userId in new[] { "alice", "bob", "carol" })
        {
            var user = Substitute.For<IUser>();
            user.UserId.Returns(userId);
            user.Name.Returns(userId);
            await _game.JoinAsync(user);
        }

        await _game.StartAsync(_game.Players[0].User);
    }

    [TearDown]
    public async Task TearDown() => await _game.CancelAsync();

    private async Task OpenRoundAsync(string bid = "11")
    {
        var user = _game.Players[0].User;
        _randomService.NextInt(1, 7).Returns(HIDDEN_VALUE);
        await _game.RollAsync(user, HiddenDice, isHidden: true);
        _randomService.NextInt(1, 7).Returns(OPEN_VALUE);
        await _game.RollAsync(user, OpenDice, isHidden: false);
        await _game.BidAsync(user, LiarsPokerHand.Parse(bid));
    }

    /// <summary>
    /// Decoded, as the renderer writes the dice as HTML entities: looking for their symbol in the raw HTML
    /// would never find them.
    /// </summary>
    private async Task<string> RenderAsync(string template, LiarsPokerPlayer viewer = null) =>
        WebUtility.HtmlDecode(await RenderAsync($"Games/LiarsPoker/LiarsPoker{template}", new LiarsPokerViewModel
        {
            Culture = Culture,
            BotName = "Bot",
            Trigger = "-",
            RoomId = "myroom",
            Game = _game,
            Viewer = viewer
        }));

    [Test]
    public async Task Test_Table_ShouldShowTheOpenDice_AndOnlyCountTheHiddenOnes()
    {
        await OpenRoundAsync();

        var html = await RenderAsync("Table");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain(OpenSymbol));
            Assert.That(html, Does.Not.Contain(HiddenSymbol));
            Assert.That(html.Split(LiarsPokerConstants.HIDDEN_DIE_STYLE), Has.Length.EqualTo(HiddenDice.Length + 1));
        }
    }

    [Test]
    public async Task Test_Hand_ShouldOnlyShowTheHiddenDice_ToWhoRolledThem()
    {
        await OpenRoundAsync();

        var bidderHtml = await RenderAsync("Hand", _game.Players[0]);
        var receiverHtml = await RenderAsync("Hand", _game.Players[1]);
        var otherHtml = await RenderAsync("Hand", _game.Players[2]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(bidderHtml, Does.Contain(HiddenSymbol));
            Assert.That(receiverHtml, Does.Not.Contain(HiddenSymbol));
            Assert.That(otherHtml, Does.Not.Contain(HiddenSymbol));
        }
    }

    [Test]
    public async Task Test_Hand_ShouldOfferToAcceptOrCallTheBluff_OnlyToTheReceiver()
    {
        await OpenRoundAsync();

        var receiverHtml = await RenderAsync("Hand", _game.Players[1]);
        var otherHtml = await RenderAsync("Hand", _game.Players[2]);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(receiverHtml, Does.Contain("/w Bot, -lpa myroom,"));
            Assert.That(receiverHtml, Does.Contain("/w Bot, -lpl myroom,"));
            Assert.That(otherHtml, Does.Not.Contain("-lpa").And.Not.Contain("-lpl"));
        }
    }

    [Test]
    public async Task Test_Hand_ShouldKeepTheCupClosed_UntilThePlayerLooks()
    {
        await OpenRoundAsync();
        var receiver = _game.Players[1];
        await _game.AcceptAsync(receiver.User);
        var closedHtml = await RenderAsync("Hand", receiver);
        await _game.LookAsync(receiver.User);

        var openHtml = await RenderAsync("Hand", receiver);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(closedHtml, Does.Not.Contain(HiddenSymbol));
            Assert.That(closedHtml, Does.Not.Contain("liarspoker_bid_truth_button"), "it would name the hidden dice");
            Assert.That(closedHtml, Does.Contain("-lplook myroom"));
            Assert.That(closedHtml, Does.Contain("-lpb myroom, 22\""), "announcing without looking is allowed");
            Assert.That(closedHtml, Does.Not.Contain("-lproll myroom, cup 1\""));
            Assert.That(openHtml, Does.Contain(HiddenSymbol));
            Assert.That(openHtml, Does.Contain("-lproll myroom, cup 1\""));
            Assert.That(openHtml, Does.Not.Contain("-lpb myroom"), "a die has to be rolled first");
        }
    }

    [Test]
    public async Task Test_Hand_ShouldLetThePlayerWriteTheirAnnouncement()
    {
        await OpenRoundAsync();
        await _game.AcceptAsync(_game.Players[1].User);

        var html = await RenderAsync("Hand", _game.Players[1]);

        Assert.That(html, Does.Contain("data-submitsend=\"/w Bot, -lpb myroom, {hand}\"").And.Contain("name=\"hand\""));
    }

    [Test]
    public async Task Test_Table_ShouldRevealEveryDie_OnceTheRoundIsOver()
    {
        await OpenRoundAsync(bid: "11");
        await _game.ChallengeAsync(_game.Players[1].User);

        var html = await RenderAsync("Table");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(html, Does.Contain(HiddenSymbol));
            Assert.That(html, Does.Contain("liarspoker_round_challenge"));
        }
    }

    // Showdown's chat ignores flexbox, which breaks the layout without a word.
    [TestCase("Lobby")]
    [TestCase("Table")]
    [TestCase("Hand")]
    [TestCase("Log")]
    [TestCase("Sub")]
    [TestCase("Result")]
    [TestCase("Cancelled")]
    public async Task Test_Templates_ShouldRenderWithoutFlexbox(string template)
    {
        await OpenRoundAsync();

        var html = await RenderAsync(template, _game.Players[1]);

        Assert.That(html, Is.Not.Null.And.Not.Contain("flex"));
    }
}
