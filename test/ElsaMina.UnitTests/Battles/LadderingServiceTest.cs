using ElsaMina.Battles;
using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.System;
using ElsaMina.Core.Services.UserData;
using NSubstitute;

namespace ElsaMina.UnitTests.Battles;

[TestFixture]
public class LadderingServiceTest
{
    private const string FORMAT = "gen9randombattle";
    private const string SEARCH = "/search gen9randombattle";
    private const string TEAM = "packedteam";
    private const int TARGET_ELO = 2200;
    private const string ROOM = "battle-gen9randombattle-1";
    private const string NEXT_ROOM = "battle-gen9randombattle-2-hiddenpw";
    private static readonly string[] IN_GAME = [ROOM];
    private static readonly string[] IN_NEXT_GAME = [NEXT_ROOM];
    private static readonly string[] NO_GAME = [];
    private static readonly DateTimeOffset START = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private IBattleTeamSender _teamSender;
    private IBattleTeamsService _battleTeamsService;
    private IClockService _clockService;
    private ISystemService _systemService;
    private ILadderRatingService _ladderRatingService;
    private LadderingService _ladderingService;
    private DateTimeOffset _now;
    private readonly List<(TimeSpan Delay, TaskCompletionSource Completion)> _sleeps = [];
    private readonly List<int> _reachedElos = [];

    [SetUp]
    public void SetUp()
    {
        _teamSender = Substitute.For<IBattleTeamSender>();
        _battleTeamsService = Substitute.For<IBattleTeamsService>();
        _battleTeamsService.GetTeam(FORMAT).Returns(TEAM);
        _clockService = Substitute.For<IClockService>();
        _systemService = Substitute.For<ISystemService>();
        _ladderRatingService = Substitute.For<ILadderRatingService>();
        _now = START;
        _sleeps.Clear();
        _reachedElos.Clear();
        _clockService.CurrentUtcDateTimeOffset.Returns(_ => _now);
        _systemService.SleepAsync(Arg.Any<TimeSpan>(), Arg.Any<CancellationToken>()).Returns(callInfo =>
        {
            var completion = new TaskCompletionSource();
            callInfo.Arg<CancellationToken>().Register(() => completion.TrySetCanceled());
            _sleeps.Add((callInfo.Arg<TimeSpan>(), completion));
            return completion.Task;
        });
        _ladderingService = new LadderingService(_teamSender, _battleTeamsService, _clockService, _systemService,
            _ladderRatingService);
    }

    private void SetElo(double elo) => SetRatings(new Dictionary<string, UserDataRankingDto>
    {
        [FORMAT] = new() { Elo = elo }
    });

    private void SetRatings(IReadOnlyDictionary<string, UserDataRankingDto> ratings) =>
        _ladderRatingService.GetRatingsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ratings));

    private void StartUntilTarget() => _ladderingService.StartUntil(FORMAT, TARGET_ELO, _reachedElos.Add);

    // Completed from the thread pool, where the service's continuation runs inline before Task.Run ends
    private async Task ElapseLastSleepAsync()
    {
        var (delay, completion) = _sleeps[^1];
        _now += delay;
        await Task.Run(() => completion.TrySetResult());
    }

    [Test]
    public void Test_Start_ShouldSearchFormat()
    {
        // Act
        _ladderingService.Start(FORMAT);

        // Assert
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnBattleEnded_ShouldSearchAgain_WhenLaddering()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnBattleEnded_ShouldNotSearch_WhenNotLaddering()
    {
        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        _teamSender.DidNotReceiveWithAnyArgs().SendWithTeam(default, default);
    }

    [Test]
    public void Test_OnSearchStateUpdated_ShouldSearch_WhenNeitherSearchingNorInGame()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);

        // Act
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);

        // Assert
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnBattleEnded_ShouldNotSearchTwice_WhenSearchStateUpdateAlreadySearched()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnBattleEnded_ShouldNotSearch_WhenTheNextSearchIsQueued()
    {
        // Arrange: the updatesearch sent as the battle ended searched, and the server queued that search
        _ladderingService.Start(FORMAT);
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);
        _ladderingService.OnSearchStateUpdated(true, NO_GAME);

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnBattleEnded_ShouldNotSearch_WhenTheNextBattleAlreadyStarted()
    {
        // Arrange: that search was matched at once, before the ended battle's replay was saved
        _ladderingService.Start(FORMAT);
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);
        _ladderingService.OnSearchStateUpdated(false, IN_NEXT_GAME);

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnSearchStateUpdated_ShouldNotSearchAgain_WhenSearchAwaitsConfirmation()
    {
        // Arrange
        _ladderingService.Start(FORMAT);

        // Act
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);

        // Assert
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_OnSearchStateUpdated_ShouldIgnoreUpdate_WhenNotLaddering()
    {
        // Act
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);

        // Assert
        _teamSender.DidNotReceiveWithAnyArgs().SendWithTeam(default, default);
    }

    [Test]
    public async Task Test_Search_ShouldRetryAfterDelay_WhenServerDoesNotConfirmIt()
    {
        // Arrange
        _ladderingService.Start(FORMAT);

        // Act
        await ElapseLastSleepAsync();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_sleeps[0].Delay, Is.EqualTo(LadderingService.SEARCH_CONFIRMATION_TIMEOUT));
            Assert.That(_sleeps[^1].Delay, Is.EqualTo(LadderingService.FIRST_RETRY_DELAY));
        }

        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);

        // Act
        await ElapseLastSleepAsync();

        // Assert
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_Search_ShouldWaitLongerBetweenRetries_WhenSearchesKeepFailing()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        var retryDelays = new List<TimeSpan>();

        // Act
        for (var i = 0; i < 5; i++)
        {
            await ElapseLastSleepAsync();
            retryDelays.Add(_sleeps[^1].Delay);
            await ElapseLastSleepAsync();
        }

        // Assert
        Assert.That(retryDelays, Is.EqualTo(new[]
        {
            TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(3),
            TimeSpan.FromMinutes(3)
        }));
        _teamSender.Received(6).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_Search_ShouldResetRetryDelay_WhenSearchIsConfirmed()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        await ElapseLastSleepAsync();
        await ElapseLastSleepAsync();
        await ElapseLastSleepAsync();
        await ElapseLastSleepAsync();
        _ladderingService.OnSearchStateUpdated(true, NO_GAME);
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);

        // Act
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_sleeps[^1].Delay, Is.EqualTo(LadderingService.FIRST_RETRY_DELAY));
    }

    [Test]
    public async Task Test_OnSearchStateUpdated_ShouldCancelRetry_WhenSearchIsConfirmed()
    {
        // Arrange
        _ladderingService.Start(FORMAT);

        // Act
        _ladderingService.OnSearchStateUpdated(true, NO_GAME);
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_sleeps, Has.Count.EqualTo(1));
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_Stop_ShouldCancelRetry()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        await ElapseLastSleepAsync();

        // Act
        _ladderingService.Stop();
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_ladderingService.IsLaddering, Is.False);
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_Search_ShouldWaitForRateLimitWindow_WhenTooManySearchesWereSent()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        for (var i = 1; i < LadderingService.MAX_SEARCHES_PER_WINDOW; i++)
        {
            _ladderingService.OnSearchStateUpdated(false, IN_GAME);
            _now += TimeSpan.FromSeconds(10);
            _ladderingService.OnSearchStateUpdated(false, NO_GAME);
        }

        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        _now += TimeSpan.FromSeconds(10);

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        var expectedDelay = LadderingService.SEARCH_WINDOW - TimeSpan.FromSeconds(10 * LadderingService.MAX_SEARCHES_PER_WINDOW);
        Assert.That(_sleeps[^1].Delay, Is.EqualTo(expectedDelay));
        _teamSender.Received(LadderingService.MAX_SEARCHES_PER_WINDOW).SendWithTeam(TEAM, SEARCH);

        // Act
        await ElapseLastSleepAsync();

        // Assert
        _teamSender.Received(LadderingService.MAX_SEARCHES_PER_WINDOW + 1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_Search_ShouldNotWait_WhenOldSearchesLeftRateLimitWindow()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        for (var i = 1; i < LadderingService.MAX_SEARCHES_PER_WINDOW; i++)
        {
            _ladderingService.OnSearchStateUpdated(false, IN_GAME);
            _ladderingService.OnSearchStateUpdated(false, NO_GAME);
        }

        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        _now += LadderingService.SEARCH_WINDOW;

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert
        _teamSender.Received(LadderingService.MAX_SEARCHES_PER_WINDOW + 1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public void Test_Status_ShouldTellFormatAndStart_WhenLaddering()
    {
        // Arrange
        _ladderingService.Start(FORMAT);
        _now += TimeSpan.FromMinutes(5);

        // Act
        _ladderingService.Start(FORMAT);
        var status = _ladderingService.Status;

        // Assert: starting the same format again keeps when it started
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.IsLaddering, Is.True);
            Assert.That(status.Format, Is.EqualTo(FORMAT));
            Assert.That(status.Since, Is.EqualTo(START));
            Assert.That(status.IsWaitingForConfirmation, Is.True);
        }
    }

    [Test]
    public void Test_Status_ShouldBeOff_WhenStopped()
    {
        // Arrange
        _ladderingService.Start(FORMAT);

        // Act
        _ladderingService.Stop();
        var status = _ladderingService.Status;

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.IsLaddering, Is.False);
            Assert.That(status.Since, Is.Null);
            Assert.That(status.NextSearchAt, Is.Null);
        }
    }

    [Test]
    public void Test_Status_ShouldTellServerSearchState_WhenUpdated()
    {
        // Arrange
        _ladderingService.Start(FORMAT);

        // Act
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        var status = _ladderingService.Status;

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.IsInGame, Is.True);
            Assert.That(status.IsSearching, Is.False);
            Assert.That(status.IsWaitingForConfirmation, Is.False);
        }
    }

    [Test]
    public async Task Test_Status_ShouldTellNextSearch_WhenRetrying()
    {
        // Arrange
        _ladderingService.Start(FORMAT);

        // Act
        await ElapseLastSleepAsync();
        var status = _ladderingService.Status;

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(status.NextSearchAt, Is.EqualTo(_now + LadderingService.FIRST_RETRY_DELAY));
            Assert.That(status.FailedSearchCount, Is.EqualTo(1));
            Assert.That(status.IsWaitingForConfirmation, Is.False);
        }

        // Act
        await ElapseLastSleepAsync();

        // Assert: the retry was sent
        Assert.That(_ladderingService.Status.NextSearchAt, Is.Null);
    }

    [Test]
    public async Task Test_StartUntil_ShouldSearch_WhenEloIsBelowTarget()
    {
        // Arrange
        SetElo(2150);
        StartUntilTarget();

        // Assert: nothing is searched before the rating is known
        _teamSender.DidNotReceiveWithAnyArgs().SendWithTeam(default, default);

        // Act
        await ElapseLastSleepAsync();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_sleeps[0].Delay, Is.EqualTo(TimeSpan.Zero));
            Assert.That(_reachedElos, Is.Empty);
            Assert.That(_ladderingService.IsLaddering, Is.True);
        }

        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_StartUntil_ShouldStopWithoutSearching_WhenEloAlreadyReachesTarget()
    {
        // Arrange: the ladder shows 2199.5 as 2200
        SetElo(2199.5);
        StartUntilTarget();

        // Act
        await ElapseLastSleepAsync();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reachedElos, Is.EqualTo(new[] { TARGET_ELO }));
            Assert.That(_ladderingService.IsLaddering, Is.False);
            Assert.That(_ladderingService.Status.TargetElo, Is.Null);
        }

        _teamSender.DidNotReceiveWithAnyArgs().SendWithTeam(default, default);
    }

    [Test]
    public async Task Test_OnBattleEnded_ShouldStopOnceLadderIsUpdated_WhenEloReachesTarget()
    {
        // Arrange
        SetElo(2190);
        StartUntilTarget();
        await ElapseLastSleepAsync();
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        SetElo(2213.2);

        // Act
        _ladderingService.OnBattleEnded(ROOM);

        // Assert: the rating is read once the ladder had time to count the battle
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_sleeps[^1].Delay, Is.EqualTo(LadderingService.RATING_UPDATE_DELAY));
            Assert.That(_reachedElos, Is.Empty);
        }

        // Act
        await ElapseLastSleepAsync();

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_reachedElos, Has.Count.EqualTo(1).And.Contains(2213));
            Assert.That(_ladderingService.IsLaddering, Is.False);
        }

        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_OnBattleEnded_ShouldSearchAgain_WhenEloIsStillBelowTarget()
    {
        // Arrange
        SetElo(2190);
        StartUntilTarget();
        await ElapseLastSleepAsync();
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        SetElo(2176);

        // Act
        _ladderingService.OnBattleEnded(ROOM);
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_reachedElos, Is.Empty);
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_OnSearchStateUpdated_ShouldNotCheckRatingTwice_WhenBattleEndAlreadyStartedCheck()
    {
        // Arrange
        SetElo(2190);
        StartUntilTarget();
        await ElapseLastSleepAsync();
        _ladderingService.OnSearchStateUpdated(false, IN_GAME);
        _ladderingService.OnBattleEnded(ROOM);
        var sleepCount = _sleeps.Count;

        // Act
        _ladderingService.OnSearchStateUpdated(false, NO_GAME);
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_sleeps, Has.Count.EqualTo(sleepCount + 1));
        await _ladderRatingService.Received(2).GetRatingsAsync(Arg.Any<CancellationToken>());
        _teamSender.Received(2).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_StartUntil_ShouldSearch_WhenBotIsNotRatedInFormatYet()
    {
        // Arrange
        SetRatings(new Dictionary<string, UserDataRankingDto>());
        StartUntilTarget();

        // Act
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_reachedElos, Is.Empty);
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_StartUntil_ShouldSearchAnyway_WhenRatingsAreUnavailable()
    {
        // Arrange
        SetRatings(null);
        StartUntilTarget();

        // Act
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_ladderingService.IsLaddering, Is.True);
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_StartUntil_ShouldSearchAnyway_WhenGettingRatingsFails()
    {
        // Arrange
        _ladderRatingService.GetRatingsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyDictionary<string, UserDataRankingDto>>(
                new HttpRequestException("unreachable")));
        StartUntilTarget();

        // Act
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_ladderingService.IsLaddering, Is.True);
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_Stop_ShouldCancelRatingCheck()
    {
        // Arrange
        SetElo(2250);
        StartUntilTarget();

        // Act
        _ladderingService.Stop();
        await ElapseLastSleepAsync();

        // Assert
        Assert.That(_reachedElos, Is.Empty);
        await _ladderRatingService.DidNotReceiveWithAnyArgs().GetRatingsAsync();
        _teamSender.DidNotReceiveWithAnyArgs().SendWithTeam(default, default);
    }

    [Test]
    public void Test_Start_ShouldLadderWithoutTarget_WhenLadderingUntilTarget()
    {
        // Arrange
        StartUntilTarget();

        // Act
        _ladderingService.Start(FORMAT);

        // Assert
        Assert.That(_ladderingService.Status.TargetElo, Is.Null);
        _teamSender.Received(1).SendWithTeam(TEAM, SEARCH);
    }

    [Test]
    public async Task Test_Status_ShouldTellTargetAndRatingCheck_WhenLadderingUntilTarget()
    {
        // Arrange
        SetElo(2150);
        StartUntilTarget();

        // Act
        var checking = _ladderingService.Status;
        await ElapseLastSleepAsync();
        var searching = _ladderingService.Status;

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(checking.TargetElo, Is.EqualTo(TARGET_ELO));
            Assert.That(checking.IsCheckingRating, Is.True);
            Assert.That(searching.TargetElo, Is.EqualTo(TARGET_ELO));
            Assert.That(searching.IsCheckingRating, Is.False);
            Assert.That(searching.IsWaitingForConfirmation, Is.True);
        }
    }
}
