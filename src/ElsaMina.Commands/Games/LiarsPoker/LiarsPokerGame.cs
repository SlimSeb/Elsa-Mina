using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Templates;
using JetBrains.Annotations;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Liar's poker with dice, by the rules of https://fr.wikipedia.org/wiki/Poker_menteur: one hand of five
/// dice goes around the table, partly hidden under a cup, and each player has to announce more than the
/// one before them, or call them a liar. Only announcements count, never the dice behind them.
/// </summary>
public class LiarsPokerGame : SubstitutableCardGame<LiarsPokerPlayer>, ILiarsPokerGame
{
    private readonly IRandomService _randomService;
    private readonly IConfiguration _configuration;

    private readonly List<LiarsPokerDie> _dice = Enumerable.Range(1, LiarsPokerConstants.DICE_COUNT)
        .Select(number => new LiarsPokerDie(number))
        .ToList();

    private readonly List<LiarsPokerPlayer> _eliminatedPlayers = [];

    /// <summary>
    /// +1 when the board goes down the list of players, -1 when it goes up.
    /// </summary>
    private int _direction = 1;

    /// <summary>
    /// Whether the last player to hold the board saw what is under the cup.
    /// </summary>
    private bool _isCupKnown;

    [UsedImplicitly]
    public LiarsPokerGame(IRandomService randomService, ITemplatesManager templatesManager,
        IConfiguration configuration)
        : this(randomService, templatesManager, configuration, LiarsPokerConstants.TURN_TIMEOUT)
    {
    }

    public LiarsPokerGame(IRandomService randomService, ITemplatesManager templatesManager,
        IConfiguration configuration, TimeSpan turnTimeout)
        : base(templatesManager, turnTimeout, LiarsPokerConstants.TURN_TIMEOUT_WARNING_REMAINING)
    {
        _randomService = randomService;
        _configuration = configuration;
    }

    public override string Identifier => nameof(LiarsPokerGame);

    public LiarsPokerPhase Phase { get; private set; } = LiarsPokerPhase.Lobby;

    public override bool IsInLobby => Phase == LiarsPokerPhase.Lobby;

    protected override string ResourcePrefix => "liarspoker";
    protected override string TemplateFolder => "LiarsPoker";
    protected override int MinPlayers => LiarsPokerConstants.MIN_PLAYERS;
    protected override int MaxPlayers => LiarsPokerConstants.MAX_PLAYERS;
    protected override bool IsFinished => Phase == LiarsPokerPhase.Finished;

    protected override bool IsAcceptingActions =>
        Phase is LiarsPokerPhase.Opening or LiarsPokerPhase.Deciding or LiarsPokerPhase.Rolling;

    protected override LiarsPokerPlayer CreatePlayer(IUser user) => new(user);

    protected override void MarkFinished() => Phase = LiarsPokerPhase.Finished;

    // An eliminated seat has nothing left to play.
    protected override bool CanBeSubstituted(LiarsPokerPlayer player) => !player.IsEliminated;

    public Task<(bool Success, string MessageKey, object[] Args)> LeaveAsync(IUser user) => LeaveSeatAsync(user);

    public LiarsPokerPlayer CurrentPlayer => IsAcceptingActions ? CurrentSeat : null;
    public LiarsPokerPlayer NextPlayer => IsAcceptingActions ? NextSeatInGame(CurrentTurnIndex) : null;

    public int RoundNumber { get; private set; }
    public int MaxPoints { get; set; } = LiarsPokerConstants.DEFAULT_MAX_POINTS;

    public IReadOnlyList<LiarsPokerDie> Dice => _dice;
    public LiarsPokerBid CurrentBid { get; private set; }
    public LiarsPokerRoundResult LastRound { get; private set; }

    public IReadOnlyList<LiarsPokerPlayer> Standings =>
    [
        .. Seats.Where(player => !player.IsEliminated).OrderBy(player => player.Points),
        .. _eliminatedPlayers.AsEnumerable().Reverse()
    ];

    public bool CanChangeDirection => Phase == LiarsPokerPhase.Opening && PlayersLeft > 2;

    public bool MustRoll => Phase == LiarsPokerPhase.Rolling && _isCupKnown
                                                             && _dice.All(die => !die.IsRolledThisTurn);

    private int PlayersLeft => Seats.Count(player => !player.IsEliminated);

    public bool CanSeeCup(LiarsPokerPlayer player) =>
        player is not null && _isCupKnown && Phase switch
        {
            LiarsPokerPhase.Opening or LiarsPokerPhase.Rolling => player == CurrentPlayer,
            LiarsPokerPhase.Deciding => player == CurrentBid.Player,
            _ => false
        };

    public string Describe(LiarsPokerHand hand) => hand.Describe(Context.GetString);

    public IReadOnlyList<LiarsPokerHand> GetBidOptions()
    {
        if (Phase is not (LiarsPokerPhase.Opening or LiarsPokerPhase.Rolling))
        {
            return [];
        }

        var options = LiarsPokerHand.Above(CurrentBid?.Hand).Where(hand => hand.AnnouncedKickers.Count == 0
            || (hand.AnnouncedKickers.Count == 1 && HasSameCombinationAsCurrentBid(hand)));
        return CurrentBid is null ? [LiarsPokerHand.Nothing, .. options] : options.ToList();
    }

    private bool HasSameCombinationAsCurrentBid(LiarsPokerHand hand) =>
        CurrentBid is not null
        && hand.Combination == CurrentBid.Hand.Combination
        && hand.MainValues.SequenceEqual(CurrentBid.Hand.MainValues);

    #region Rounds

    protected override async Task StartDealAsync()
    {
        OnStart();
        _randomService.ShuffleInPlace(Seats);
        await BeginRoundAsync(Seats[0]);
    }

    private async Task BeginRoundAsync(LiarsPokerPlayer starter)
    {
        RoundNumber++;
        CurrentBid = null;
        _isCupKnown = false;
        foreach (var die in _dice)
        {
            die.Value = 0;
            die.IsHidden = false;
            die.IsRolledThisTurn = false;
        }

        Phase = LiarsPokerPhase.Opening;
        CurrentTurnIndex = SeatIndexOf(starter);
        LogEvent("liarspoker_round_started", RoundNumber, starter.Name);

        await RenderAllAsync(resendPublic: true, resendLog: true);
        RestartTurnTimer();
    }

    /// <summary>
    /// Gives the loser of the round their point, then lets them open the next one. A player this
    /// eliminates leaves that to the one after them.
    /// </summary>
    private async Task LoseRoundAsync(LiarsPokerPlayer loser)
    {
        loser.Points++;
        LogEvent("liarspoker_point_taken", loser.Name, loser.Points, MaxPoints);

        if (loser.Points < MaxPoints)
        {
            await BeginRoundAsync(loser);
            return;
        }

        loser.IsEliminated = true;
        _eliminatedPlayers.Add(loser);
        LogEvent("liarspoker_eliminated", loser.Name);

        if (loser.WantsSub)
        {
            loser.WantsSub = false;
            await RenderSubPanelAsync();
        }

        if (PlayersLeft > 1)
        {
            await BeginRoundAsync(NextSeatInGame(SeatIndexOf(loser)));
            return;
        }

        Phase = LiarsPokerPhase.Finished;
        StopTurnTimer();
        ClearSubPanel();
        await RenderAllAsync();
        OnEnd();
    }

    private LiarsPokerPlayer NextSeatInGame(int seatIndex)
    {
        do
        {
            seatIndex = (seatIndex + _direction + Seats.Count) % Seats.Count;
        } while (Seats[seatIndex].IsEliminated);

        return Seats[seatIndex];
    }

    #endregion

    #region Dice

    public Task<LiarsPokerRejection> RollAsync(IUser user, IReadOnlyList<int> diceNumbers, bool isHidden) =>
        PlayMoveAsync(user, async player =>
        {
            if (Phase is not (LiarsPokerPhase.Opening or LiarsPokerPhase.Rolling))
            {
                return null;
            }

            var dice = FindDice(diceNumbers);
            if (dice.Count == 0)
            {
                return new LiarsPokerRejection("liarspoker_dice_invalid", LiarsPokerConstants.DICE_COUNT);
            }

            if (dice.Any(die => die.IsRolledThisTurn))
            {
                return new LiarsPokerRejection("liarspoker_roll_only_once");
            }

            if (!_isCupKnown && dice.Any(die => die.IsHidden))
            {
                return new LiarsPokerRejection("liarspoker_roll_look_first");
            }

            Roll(player, dice, isHidden);
            await RenderMoveAsync(player);
            RestartTurnTimer();
            return null;
        });

    /// <summary>
    /// Lifting the cup to roll dice under it shows what was already there.
    /// </summary>
    private void Roll(LiarsPokerPlayer player, List<LiarsPokerDie> dice, bool isHidden)
    {
        foreach (var die in dice)
        {
            die.Value = RollValue();
            die.IsHidden = isHidden;
            die.IsRolledThisTurn = true;
        }

        if (isHidden)
        {
            _isCupKnown = true;
            LogEvent("liarspoker_rolled_hidden", player.Name, dice.Count);
        }
        else
        {
            LogEvent("liarspoker_rolled_open", player.Name, FormatDice(dice.Select(die => die.Value)));
        }
    }

    public Task<LiarsPokerRejection> HideAsync(IUser user, IReadOnlyList<int> diceNumbers) =>
        PlayMoveAsync(user, async player =>
        {
            if (Phase != LiarsPokerPhase.Rolling)
            {
                return null;
            }

            var dice = FindDice(diceNumbers);
            if (dice.Count == 0 || dice.Any(die => die.IsHidden))
            {
                return new LiarsPokerRejection("liarspoker_dice_invalid", LiarsPokerConstants.DICE_COUNT);
            }

            if (_dice.Any(die => die.IsRolledThisTurn))
            {
                return new LiarsPokerRejection("liarspoker_hide_too_late");
            }

            foreach (var die in dice)
            {
                die.IsHidden = true;
            }

            LogEvent("liarspoker_hid", player.Name, FormatDice(dice.Select(die => die.Value)));
            await RenderMoveAsync(player);
            return null;
        });

    public Task LookAsync(IUser user) => PlayMoveAsync(user, async player =>
    {
        if (Phase == LiarsPokerPhase.Rolling && !_isCupKnown && _dice.Any(die => die.IsHidden))
        {
            _isCupKnown = true;
            LogEvent("liarspoker_looked", player.Name);
            await RenderMoveAsync(player);
        }

        return null;
    });

    private int RollValue() => _randomService.NextInt(1, LiarsPokerConstants.FACE_COUNT + 1);

    /// <summary>
    /// The dice with the given numbers, or none unless they are all different and on the board.
    /// </summary>
    private List<LiarsPokerDie> FindDice(IReadOnlyList<int> numbers)
    {
        var dice = _dice.Where(die => numbers.Contains(die.Number)).ToList();
        return dice.Count == numbers.Count ? dice : [];
    }

    private static string FormatDice(IEnumerable<int> values) =>
        string.Join(" ", values.OrderDescending());

    #endregion

    #region Announcements

    public Task ChangeDirectionAsync(IUser user) => PlayMoveAsync(user, async player =>
    {
        if (CanChangeDirection)
        {
            _direction = -_direction;
            await RenderPlayerPageAsync(player);
        }

        return null;
    });

    public Task<LiarsPokerRejection> BidAsync(IUser user, LiarsPokerHand hand) =>
        PlayMoveAsync(user, async player =>
        {
            if (Phase is not (LiarsPokerPhase.Opening or LiarsPokerPhase.Rolling))
            {
                return null;
            }

            if (_dice.Any(die => die.Value == 0))
            {
                return new LiarsPokerRejection("liarspoker_bid_roll_first");
            }

            if (MustRoll)
            {
                return new LiarsPokerRejection("liarspoker_must_roll");
            }

            if (CurrentBid is not null && hand.Strength <= CurrentBid.Hand.Strength)
            {
                return new LiarsPokerRejection("liarspoker_bid_too_low", Describe(CurrentBid.Hand));
            }

            await PlaceBidAsync(player, hand);
            return null;
        });

    private async Task PlaceBidAsync(LiarsPokerPlayer player, LiarsPokerHand hand)
    {
        var receiver = NextPlayer;
        CurrentBid = new LiarsPokerBid(player, hand);
        LogEvent("liarspoker_bid_made", player.Name, Describe(hand), receiver.Name);

        Phase = LiarsPokerPhase.Deciding;
        CurrentTurnIndex = SeatIndexOf(receiver);
        await RenderAllAsync();
        RestartTurnTimer();
    }

    public Task AcceptAsync(IUser user) => PlayMoveAsync(user, async player =>
    {
        if (Phase != LiarsPokerPhase.Deciding)
        {
            return null;
        }

        if (CurrentBid.Hand == LiarsPokerHand.Highest)
        {
            await PlayLastStandAsync(player);
            return null;
        }

        AcceptBid(player);
        await RenderMoveAsync(player);
        RestartTurnTimer();
        return null;
    });

    private void AcceptBid(LiarsPokerPlayer player)
    {
        Phase = LiarsPokerPhase.Rolling;
        _isCupKnown = false;
        foreach (var die in _dice)
        {
            die.IsRolledThisTurn = false;
        }

        LogEvent("liarspoker_accepted", player.Name);
    }

    public Task ChallengeAsync(IUser user) => PlayMoveAsync(user, async player =>
    {
        if (Phase == LiarsPokerPhase.Deciding)
        {
            await RevealAsync(player);
        }

        return null;
    });

    /// <summary>
    /// The announcement was true when the dice are worth at least as much.
    /// </summary>
    private async Task RevealAsync(LiarsPokerPlayer challenger)
    {
        var actualHand = LiarsPokerHand.FromDice(_dice.Select(die => die.Value));
        var isBidTrue = actualHand.Strength >= CurrentBid.Hand.Strength;
        var loser = isBidTrue ? challenger : CurrentBid.Player;

        LastRound = new LiarsPokerRoundResult(CurrentBid, challenger, actualHand, loser, IsLastStand: false);
        LogEvent(isBidTrue ? "liarspoker_revealed_true" : "liarspoker_revealed_bluff", challenger.Name,
            CurrentBid.Player.Name, Describe(actualHand));
        await LoseRoundAsync(loser);
    }

    /// <summary>
    /// Nothing beats five 6s: who accepts them has to roll five 6s too, in a few throws. The 6s are kept
    /// from one throw to the next, as nothing else could be worth doing.
    /// </summary>
    private async Task PlayLastStandAsync(LiarsPokerPlayer player)
    {
        LogEvent("liarspoker_last_stand", player.Name, LiarsPokerConstants.LAST_STAND_THROWS);

        var values = new int[LiarsPokerConstants.DICE_COUNT];
        for (var i = 1; i <= LiarsPokerConstants.LAST_STAND_THROWS; i++)
        {
            values = values.Select(value => value == LiarsPokerConstants.FACE_COUNT ? value : RollValue()).ToArray();
            LogEvent("liarspoker_last_stand_throw", i, FormatDice(values));
            if (values.All(value => value == LiarsPokerConstants.FACE_COUNT))
            {
                break;
            }
        }

        var hand = LiarsPokerHand.FromDice(values);
        var hasSucceeded = hand == LiarsPokerHand.Highest;
        LastRound = new LiarsPokerRoundResult(CurrentBid, player, hand, hasSucceeded ? null : player,
            IsLastStand: true);

        if (hasSucceeded)
        {
            LogEvent("liarspoker_last_stand_won", player.Name);
            await BeginRoundAsync(player);
            return;
        }

        await LoseRoundAsync(player);
    }

    #endregion

    #region Turns

    /// <summary>
    /// Runs a move with the game locked, and ignores the users whose turn it is not.
    /// </summary>
    private async Task<LiarsPokerRejection> PlayMoveAsync(IUser user,
        Func<LiarsPokerPlayer, Task<LiarsPokerRejection>> move)
    {
        LiarsPokerRejection rejection = null;
        await RunActionAsync(async () =>
        {
            var player = CurrentPlayer;
            if (player is not null && player.UserId == user.UserId)
            {
                rejection = await move(player);
            }
        });
        return rejection;
    }

    /// <summary>
    /// Shows a move that keeps the turn. The other players' pages wait for the announcement: the room
    /// follows on the public panel, and the one who plays should not wait behind everybody's pages.
    /// </summary>
    private async Task RenderMoveAsync(LiarsPokerPlayer player)
    {
        await RenderPlayerPageAsync(player);
        await RenderPublicAsync();
        await RenderPublicLogAsync();
    }

    /// <summary>
    /// An absent player is taken to accept the hand and announce the next one up, the variant the rules
    /// give for them. Five 6s have no next one: they are called instead.
    /// </summary>
    protected override async Task OnTurnTimeoutAsync()
    {
        var player = CurrentPlayer;
        if (player is null)
        {
            return;
        }

        LogEvent("liarspoker_timed_out", player.Name);

        if (Phase == LiarsPokerPhase.Deciding)
        {
            if (CurrentBid.Hand == LiarsPokerHand.Highest)
            {
                await RevealAsync(player);
                return;
            }

            AcceptBid(player);
        }

        var missingDice = _dice.Where(die => die.Value == 0).ToList();
        if (missingDice.Count > 0)
        {
            Roll(player, missingDice, isHidden: true);
        }

        if (MustRoll)
        {
            Roll(player, [_dice.Where(die => die.IsHidden).MinBy(die => die.Value)], isHidden: true);
        }

        await PlaceBidAsync(player, CurrentBid is null
            ? LiarsPokerHand.Nothing
            : LiarsPokerHand.Above(CurrentBid.Hand).First());
    }

    protected override IEnumerable<LiarsPokerPlayer> GetTurnWarningRecipients() =>
        CurrentPlayer is null ? [] : [CurrentPlayer];

    #endregion

    protected override LiarsPokerViewModel BuildModel(LiarsPokerPlayer viewer) => new()
    {
        Culture = Context.Culture,
        BotName = _configuration.Name,
        Trigger = _configuration.Trigger,
        RoomId = Context.RoomId,
        Game = this,
        Viewer = viewer
    };
}
