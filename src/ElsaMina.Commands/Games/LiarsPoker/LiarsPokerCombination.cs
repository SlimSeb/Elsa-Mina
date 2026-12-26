namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// What five dice are worth, weakest first: the order of the values is the order of the hands.
/// </summary>
public enum LiarsPokerCombination
{
    Nothing,
    Pair,
    TwoPairs,
    ThreeOfAKind,
    SmallStraight,
    LargeStraight,
    FullHouse,
    FourOfAKind,
    FiveOfAKind
}
