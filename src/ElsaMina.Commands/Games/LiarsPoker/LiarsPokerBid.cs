namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// What a player claims the dice are when passing the board on.
/// </summary>
public sealed record LiarsPokerBid(LiarsPokerPlayer Player, LiarsPokerHand Hand);
