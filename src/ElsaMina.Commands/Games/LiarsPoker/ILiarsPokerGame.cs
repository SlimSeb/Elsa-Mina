using ElsaMina.Commands.Games.Cards;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Games.LiarsPoker;

public interface ILiarsPokerGame : ILeavableCardGame, IResendableCardGame, ISubstitutableCardGame
{
    IReadOnlyList<LiarsPokerPlayer> Players { get; }
    int PlayerCount { get; }
    LiarsPokerPhase Phase { get; }
    LiarsPokerPlayer CurrentPlayer { get; }

    /// <summary>
    /// Who receives the board once the current player has made their announcement.
    /// </summary>
    LiarsPokerPlayer NextPlayer { get; }

    int RoundNumber { get; }
    int MaxPoints { get; set; }

    IReadOnlyList<LiarsPokerDie> Dice { get; }
    LiarsPokerBid CurrentBid { get; }
    LiarsPokerRoundResult LastRound { get; }

    /// <summary>
    /// The players from the winner down to the first one eliminated.
    /// </summary>
    IReadOnlyList<LiarsPokerPlayer> Standings { get; }

    IReadOnlyList<string> Log { get; }

    bool CanChangeDirection { get; }

    /// <summary>
    /// Whether the current player looked under the cup and has not rolled a die since they received it.
    /// </summary>
    bool MustRoll { get; }

    /// <summary>
    /// Whether the given player knows what is under the cup.
    /// </summary>
    bool CanSeeCup(LiarsPokerPlayer player);

    /// <summary>
    /// The announcements worth a button, weakest first: every combination over the current one, and the
    /// same combination with a better die next to it.
    /// </summary>
    IReadOnlyList<LiarsPokerHand> GetBidOptions();

    string Describe(LiarsPokerHand hand);

    /// <summary>
    /// Rolls dice under the cup or in the open.
    /// </summary>
    /// <returns>Why the move was refused, <c>null</c> when it was played or is not the user's to play.</returns>
    Task<LiarsPokerRejection> RollAsync(IUser user, IReadOnlyList<int> diceNumbers, bool isHidden);

    /// <summary>
    /// Slides dice that are in the open under the cup, without rolling them.
    /// </summary>
    /// <inheritdoc cref="RollAsync" path="/returns"/>
    Task<LiarsPokerRejection> HideAsync(IUser user, IReadOnlyList<int> diceNumbers);

    Task LookAsync(IUser user);
    Task ChangeDirectionAsync(IUser user);

    /// <inheritdoc cref="RollAsync" path="/returns"/>
    Task<LiarsPokerRejection> BidAsync(IUser user, LiarsPokerHand hand);

    Task AcceptAsync(IUser user);
    Task ChallengeAsync(IUser user);
}
