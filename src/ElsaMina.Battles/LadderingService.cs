using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.System;
using ElsaMina.Core.Services.UserData;
using ElsaMina.Core.Utils;
using ElsaMina.Logging;

namespace ElsaMina.Battles;

public class LadderingService : ILadderingService
{
    // Showdown refuses the 13th search, challenge or team validation of an IP within 3 minutes
    // (Monitor.countPrepBattle). We leave some of them to whatever else battles from this IP
    public const int MAX_SEARCHES_PER_WINDOW = 10;
    public static readonly TimeSpan SEARCH_WINDOW = TimeSpan.FromMinutes(3);

    // The server answers an accepted search with an updatesearch once the team is validated. A refused search
    // (rate limit, server restart, invalid team) or one dropped by the chat throttle never gets one
    public static readonly TimeSpan SEARCH_CONFIRMATION_TIMEOUT = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan FIRST_RETRY_DELAY = TimeSpan.FromSeconds(30);

    // The rate limit window lasts 3 minutes at most, waiting longer brings nothing
    public static readonly TimeSpan MAX_RETRY_DELAY = TimeSpan.FromMinutes(3);

    // The ladder is updated once a battle has ended, through the login server: the new rating only shows up
    // on pokemonshowdown.com a moment after the battle
    public static readonly TimeSpan RATING_UPDATE_DELAY = TimeSpan.FromSeconds(5);

    private readonly IBattleTeamSender _teamSender;
    private readonly IBattleTeamsService _battleTeamsService;
    private readonly IClockService _clockService;
    private readonly ISystemService _systemService;
    private readonly ILadderRatingService _ladderRatingService;
    private readonly Lock _lock = new();
    private readonly Queue<DateTimeOffset> _recentSearchTimes = new();

    private string _format;
    private int? _targetElo;
    private Action<int> _onTargetReached;
    private DateTimeOffset? _since;
    private bool _isSearchUnconfirmed;
    private int _failedSearchCount;
    private CancellationTokenSource _scheduledStep;
    private DateTimeOffset? _nextSearchAt;
    private bool _isSearching;
    private IReadOnlyCollection<string> _gameRoomIds = [];
    private bool _isCheckingRating;

    public LadderingService(IBattleTeamSender teamSender, IBattleTeamsService battleTeamsService,
        IClockService clockService, ISystemService systemService, ILadderRatingService ladderRatingService)
    {
        _teamSender = teamSender;
        _battleTeamsService = battleTeamsService;
        _clockService = clockService;
        _systemService = systemService;
        _ladderRatingService = ladderRatingService;
    }

    public bool IsLaddering
    {
        get
        {
            lock (_lock)
            {
                return _format != null;
            }
        }
    }

    public string Format
    {
        get
        {
            lock (_lock)
            {
                return _format;
            }
        }
    }

    public LadderingStatus Status
    {
        get
        {
            lock (_lock)
            {
                return new LadderingStatus(_format, _since, _isSearching, _gameRoomIds.Count > 0, _isSearchUnconfirmed,
                    _nextSearchAt, _failedSearchCount)
                {
                    TargetElo = _targetElo,
                    IsCheckingRating = _isCheckingRating
                };
            }
        }
    }

    private bool IsSearchInProgress => _isSearchUnconfirmed || _scheduledStep != null;

    public void Start(string format) => Start(format, null, null);

    public void StartUntil(string format, int targetElo, Action<int> onTargetReached) =>
        Start(format, targetElo, onTargetReached);

    private void Start(string format, int? targetElo, Action<int> onTargetReached)
    {
        lock (_lock)
        {
            if (_format != format)
            {
                _since = _clockService.CurrentUtcDateTimeOffset;
            }

            _format = format;
            _targetElo = targetElo;
            _onTargetReached = onTargetReached;
            _failedSearchCount = 0;
            RequestSearch(TimeSpan.Zero);
        }
    }

    public void Stop()
    {
        lock (_lock)
        {
            StopLaddering();
        }
    }

    private void StopLaddering()
    {
        _format = null;
        _targetElo = null;
        _onTargetReached = null;
        _since = null;
        _isSearchUnconfirmed = false;
        CancelScheduledStep();
    }

    public void OnBattleEnded(string roomId)
    {
        lock (_lock)
        {
            // Showdown sends an updatesearch as the battle ends, which usually searched the next battle already (and
            // reaches the bot before this, which waits for the replay): that search may still be on its way, queued, or
            // already matched. A second /search is refused while the first is queued, but one sent while it gets
            // matched, or after it was, starts a second battle at the same time
            if (_format != null && !IsSearchInProgress && !_isSearching &&
                _gameRoomIds.All(gameRoomId => gameRoomId == roomId))
            {
                RequestSearch(RATING_UPDATE_DELAY);
            }
        }
    }

    public void OnSearchStateUpdated(bool isSearching, IReadOnlyCollection<string> gameRoomIds)
    {
        lock (_lock)
        {
            _isSearching = isSearching;
            _gameRoomIds = gameRoomIds ?? [];
            var isInGame = _gameRoomIds.Count > 0;
            if (_format == null)
            {
                return;
            }

            if (isSearching || isInGame)
            {
                // The search went through, whether an opponent was found or not
                _isSearchUnconfirmed = false;
                _failedSearchCount = 0;
                CancelScheduledStep();
                return;
            }

            // Neither searching nor playing: a battle just ended, or the server dropped the search on a reconnection
            if (!IsSearchInProgress)
            {
                RequestSearch(RATING_UPDATE_DELAY);
            }
        }
    }

    /// <summary>
    /// Searches a battle, once the bot's rating is checked when laddering until a target Elo. After a battle, the
    /// rating is read once the ladder had time to count it.
    /// </summary>
    private void RequestSearch(TimeSpan ratingUpdateDelay)
    {
        if (_targetElo == null)
        {
            SearchWithinRateLimit();
            return;
        }

        CancelScheduledStep();
        var cancellationTokenSource = new CancellationTokenSource();
        _scheduledStep = cancellationTokenSource;
        _isCheckingRating = true;
        _ = CheckRatingThenSearchAsync(ratingUpdateDelay, cancellationTokenSource);
    }

    private async Task CheckRatingThenSearchAsync(TimeSpan delay, CancellationTokenSource cancellationTokenSource)
    {
        var cancellationToken = cancellationTokenSource.Token;
        IReadOnlyDictionary<string, UserDataRankingDto> ratings;
        try
        {
            await _systemService.SleepAsync(delay, cancellationToken).ConfigureAwait(false);
            ratings = await _ladderRatingService.GetRatingsAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return;
        }
        catch (Exception exception)
        {
            // Laddering goes on: the rating is checked again after the next battle
            Log.Error(exception, "Could not get the bot's ladder ratings");
            ratings = null;
        }

        Action<int> onTargetReached;
        int reachedElo;
        lock (_lock)
        {
            // Cancelled or replaced while waiting
            if (_scheduledStep != cancellationTokenSource || _format == null)
            {
                return;
            }

            _scheduledStep = null;
            _isCheckingRating = false;
            cancellationTokenSource.Dispose();
            if (!TryGetReachedElo(ratings, out reachedElo))
            {
                SearchWithinRateLimit();
                return;
            }

            Log.Information("Elo {Elo} in {Format} reached the target of {TargetElo}, laddering stopped",
                reachedElo, _format, _targetElo);
            onTargetReached = _onTargetReached;
            StopLaddering();
        }

        onTargetReached?.Invoke(reachedElo);
    }

    // Compares the Elo rounded as the ladder shows it
    private bool TryGetReachedElo(IReadOnlyDictionary<string, UserDataRankingDto> ratings, out int elo)
    {
        elo = 0;
        if (ratings == null)
        {
            Log.Warning("Could not check the bot's Elo in {Format}, searching anyway", _format);
            return false;
        }

        if (!ratings.TryGetValue(_format.ToLowerAlphaNum(), out var rating))
        {
            return false;
        }

        elo = (int)Math.Round(rating.Elo, MidpointRounding.AwayFromZero);
        return elo >= _targetElo;
    }

    private void SearchWithinRateLimit()
    {
        var delay = GetRateLimitDelay(_clockService.CurrentUtcDateTimeOffset);
        if (delay > TimeSpan.Zero)
        {
            Log.Information("Next ladder search in {Format} in {Delay}, to stay under Showdown's rate limit",
                _format, delay);
            ScheduleSearch(delay);
            return;
        }

        SendSearch();
    }

    private void ScheduleSearch(TimeSpan delay)
    {
        ScheduleStep(delay, SendSearch);
        _nextSearchAt = _clockService.CurrentUtcDateTimeOffset + delay;
    }

    private void SendSearch()
    {
        _nextSearchAt = null;
        _recentSearchTimes.Enqueue(_clockService.CurrentUtcDateTimeOffset);
        _isSearchUnconfirmed = true;
        // Challenges and team validations change the bot's team: set the format's own before each search
        _teamSender.SendWithTeam(_battleTeamsService.GetTeam(_format), $"/search {_format}");
        ScheduleStep(SEARCH_CONFIRMATION_TIMEOUT, HandleUnconfirmedSearch);
    }

    private void HandleUnconfirmedSearch()
    {
        _isSearchUnconfirmed = false;
        _failedSearchCount++;
        var retryDelay = GetRetryDelay(_failedSearchCount);
        var rateLimitDelay = GetRateLimitDelay(_clockService.CurrentUtcDateTimeOffset);
        var delay = retryDelay > rateLimitDelay ? retryDelay : rateLimitDelay;
        Log.Warning("Ladder search in {Format} was not accepted by the server (attempt {Attempt}), retrying in {Delay}",
            _format, _failedSearchCount, delay);
        ScheduleSearch(delay);
    }

    private TimeSpan GetRateLimitDelay(DateTimeOffset now)
    {
        while (_recentSearchTimes.Count > 0 && now - _recentSearchTimes.Peek() >= SEARCH_WINDOW)
        {
            _recentSearchTimes.Dequeue();
        }

        return _recentSearchTimes.Count < MAX_SEARCHES_PER_WINDOW
            ? TimeSpan.Zero
            : _recentSearchTimes.Peek() + SEARCH_WINDOW - now;
    }

    // 30s, 1min, 2min, then 3min
    private static TimeSpan GetRetryDelay(int failedSearchCount)
    {
        var delay = FIRST_RETRY_DELAY;
        for (var i = 1; i < failedSearchCount && delay < MAX_RETRY_DELAY; i++)
        {
            delay *= 2;
        }

        return delay < MAX_RETRY_DELAY ? delay : MAX_RETRY_DELAY;
    }

    private void ScheduleStep(TimeSpan delay, Action step)
    {
        CancelScheduledStep();
        var cancellationTokenSource = new CancellationTokenSource();
        _scheduledStep = cancellationTokenSource;
        _ = RunStepAsync(delay, step, cancellationTokenSource);
    }

    private void CancelScheduledStep()
    {
        _nextSearchAt = null;
        _isCheckingRating = false;
        if (_scheduledStep == null)
        {
            return;
        }

        _scheduledStep.Cancel();
        _scheduledStep.Dispose();
        _scheduledStep = null;
    }

    private async Task RunStepAsync(TimeSpan delay, Action step, CancellationTokenSource cancellationTokenSource)
    {
        try
        {
            await _systemService.SleepAsync(delay, cancellationTokenSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_lock)
        {
            // Cancelled or replaced while waiting
            if (_scheduledStep != cancellationTokenSource || _format == null)
            {
                return;
            }

            _scheduledStep = null;
            cancellationTokenSource.Dispose();
            step();
        }
    }
}
