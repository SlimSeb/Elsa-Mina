using ElsaMina.Commands.Games.Tarot;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.IntegrationTests.Fixtures;
using NSubstitute;

namespace ElsaMina.IntegrationTests.Commands.Games.Tarot;

/// <summary>
/// Pins that a deal cancelled for a petit sec is never shown: the players only ever see the deal that
/// replaces it, and the only trace of the cancelled one is its line in the game log.
/// </summary>
[TestFixture]
public class TarotPetitSecFlowTest
{
    private static readonly string[] RedealLog = ["tarot_petit_sec_redeal"];

    private static readonly string[] EveryPlayersPage =
    [
        "page player1 tarot-#",
        "page player2 tarot-#",
        "page player3 tarot-#",
        "page player4 tarot-#"
    ];

    private readonly List<TarotGame> _games = [];

    [TearDown]
    public async Task TearDown()
    {
        foreach (var game in _games)
        {
            await game.CancelAsync();
        }

        _games.Clear();
    }

    /// <summary>
    /// Starts a four-player game on the unshuffled deck. With <paramref name="petitSecOnFirstDeal"/>, the
    /// first deal swaps the first card with the Petit, which hands player1 the petit sec.
    /// </summary>
    private async Task<(TarotGame Game, GameInteractionRecorder Recorder)> StartAsync(bool petitSecOnFirstDeal)
    {
        var recorder = new GameInteractionRecorder();
        var randomService = Substitute.For<IRandomService>();
        var configuration = Substitute.For<IConfiguration>();
        configuration.Name.Returns("ElsaMina");
        configuration.Trigger.Returns("-");

        if (petitSecOnFirstDeal)
        {
            var deckShuffles = 0;
            randomService
                .When(service => service.ShuffleInPlace(Arg.Any<IList<TarotCard>>()))
                .Do(callInfo =>
                {
                    if (deckShuffles++ > 0)
                    {
                        return;
                    }

                    var deck = callInfo.Arg<IList<TarotCard>>();
                    var petitIndex = deck.IndexOf(TarotCard.Trump(TarotCard.PETIT));
                    (deck[0], deck[petitIndex]) = (deck[petitIndex], deck[0]);
                });
        }

        var game = new TarotGame(randomService, recorder.TemplatesManager, configuration,
            Substitute.For<ITarotStatsService>());
        game.Context = recorder.Context;
        recorder.MaskGameId("tarot", game.GameId);
        _games.Add(game);

        var users = GameUsers.Players(4);
        foreach (var user in users)
        {
            await game.JoinAsync(user);
        }

        await game.StartAsync(users[0]);
        return (game, recorder);
    }

    private static bool IsLogEntry(string entry) =>
        entry.Contains("TarotLog", StringComparison.Ordinal) || entry.Contains("-log", StringComparison.Ordinal);

    [Test]
    public async Task Test_Start_ShouldShowEachPlayerOnlyTheReplacingDeal()
    {
        var (game, recorder) = await StartAsync(petitSecOnFirstDeal: true);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(game.Log, Is.EqualTo(RedealLog));
            Assert.That(recorder.EntriesOfKind("page"), Is.EquivalentTo(EveryPlayersPage));
            Assert.That(recorder.Entries.Count(entry => entry == "tpl Games/Tarot/TarotHand"), Is.EqualTo(4));
        }
    }

    [Test]
    public async Task Test_Start_ShouldPostTheLogPanel_ToExplainTheRedeal()
    {
        var (_, recorder) = await StartAsync(petitSecOnFirstDeal: true);

        Assert.That(recorder.PanelTrace(), Does.Contain("tarot-#-log new"));
    }

    /// <summary>
    /// Apart from the log, a start with a petit sec redeal looks exactly like a start without one.
    /// </summary>
    [Test]
    public async Task Test_Start_ShouldLookLikeAPlainStart_ApartFromTheLog()
    {
        var (_, redealRecorder) = await StartAsync(petitSecOnFirstDeal: true);
        var (_, plainRecorder) = await StartAsync(petitSecOnFirstDeal: false);

        var redealTrace = redealRecorder.Entries.Where(entry => !IsLogEntry(entry)).ToList();
        var plainTrace = plainRecorder.Entries.ToList();

        using (Assert.EnterMultipleScope())
        {
            Assert.That(plainTrace.Any(IsLogEntry), Is.False);
            Assert.That(redealTrace, Is.EqualTo(plainTrace));
        }
    }
}
