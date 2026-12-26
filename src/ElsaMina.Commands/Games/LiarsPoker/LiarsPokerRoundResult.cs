namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// How a round ended, shown on the table of the next one.
/// </summary>
/// <param name="Bid">The last announcement.</param>
/// <param name="Responder">Who answered it.</param>
/// <param name="ActualHand">The dice once revealed, or at the end of the last stand.</param>
/// <param name="Loser">Who takes the point, <c>null</c> when nobody does.</param>
/// <param name="IsLastStand">
/// Whether the responder accepted five 6s and had to roll them again, rather than calling the bluff.
/// </param>
public sealed record LiarsPokerRoundResult(
    LiarsPokerBid Bid,
    LiarsPokerPlayer Responder,
    LiarsPokerHand ActualHand,
    LiarsPokerPlayer Loser,
    bool IsLastStand);
