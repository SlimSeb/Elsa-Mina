using System.Globalization;

namespace ElsaMina.Commands.Games.LiarsPoker;

/// <summary>
/// Five dice, whatever their order. Rolled hands and announcements are the same thing: an announcement
/// that leaves dice out ("a pair of 3s") stands for the weakest hand it fits (3 3 4 2 1).
/// </summary>
public sealed class LiarsPokerHand
{
    public const string NOTHING_TOKEN = "0";

    private const int COMBINATION_WEIGHT = 100_000;

    /// <summary>
    /// Every possible hand, weakest first.
    /// </summary>
    private static readonly List<LiarsPokerHand> HANDS = BuildHands();

    private IReadOnlyList<int> _announcedKickers;

    private LiarsPokerHand(IEnumerable<int> dice)
    {
        var groups = dice.GroupBy(value => value)
            .OrderByDescending(group => group.Count())
            .ThenByDescending(group => group.Key)
            .ToList();

        Dice = groups.SelectMany(group => group).ToList();
        Combination = Classify(groups.Select(group => group.Count()).ToList(), Dice);
        MainValues = groups.Where(group => group.Count() > 1).Select(group => group.Key).ToList();
        Kickers = MainValues.Count == 0
            ? []
            : groups.Where(group => group.Count() == 1).Select(group => group.Key).ToList();
        Strength = (int)Combination * COMBINATION_WEIGHT
                   + Dice.Aggregate(0, (total, value) => total * 10 + value);
    }

    /// <summary>
    /// The weakest hand of all, the only one that announces no combination.
    /// </summary>
    public static LiarsPokerHand Nothing => HANDS[0];

    /// <summary>
    /// Five 6s: nothing can be announced over it.
    /// </summary>
    public static LiarsPokerHand Highest => HANDS[^1];

    /// <summary>
    /// The five dice, the ones that make the combination first, then the others from high to low.
    /// </summary>
    public IReadOnlyList<int> Dice { get; }

    public LiarsPokerCombination Combination { get; }

    /// <summary>
    /// The values that are there more than once, the most frequent first: 4 then 2 for a full house of
    /// 4s over 2s. Empty for the straights and for nothing.
    /// </summary>
    public IReadOnlyList<int> MainValues { get; }

    /// <summary>
    /// The dice left next to the combination, from high to low.
    /// </summary>
    public IReadOnlyList<int> Kickers { get; }

    /// <summary>
    /// Compares hands: the combination first, then its values, then the dice left next to it.
    /// </summary>
    public int Strength { get; }

    /// <summary>
    /// The kickers that have to be said for the announcement to mean this hand and not a weaker one.
    /// </summary>
    public IReadOnlyList<int> AnnouncedKickers => _announcedKickers ??= FindAnnouncedKickers();

    public static LiarsPokerHand FromDice(IEnumerable<int> dice)
    {
        var strength = new LiarsPokerHand(dice).Strength;
        return HANDS.First(hand => hand.Strength == strength);
    }

    /// <summary>
    /// The hands that can be announced over the given one, weakest first. Nothing is never among them:
    /// only the first announcement of a round may be nothing.
    /// </summary>
    public static IEnumerable<LiarsPokerHand> Above(LiarsPokerHand hand) =>
        HANDS.Where(candidate => candidate.Combination != LiarsPokerCombination.Nothing
                                 && (hand is null || candidate.Strength > hand.Strength));

    /// <summary>
    /// Reads an announcement written with its dice: <c>33</c> for a pair of 3s, <c>3335</c> for three 3s
    /// with a 5, <c>44422</c> for a full house, <c>12345</c> for the small straight, <c>0</c> for nothing.
    /// </summary>
    /// <returns><c>null</c> when the text is no announcement.</returns>
    public static LiarsPokerHand Parse(string text)
    {
        var token = string.Concat((text ?? string.Empty).Where(character => !char.IsWhiteSpace(character)));
        if (token == NOTHING_TOKEN)
        {
            return Nothing;
        }

        if (token.Length is 0 or > LiarsPokerConstants.DICE_COUNT
            || token.Any(character => character is < '1' or > '6'))
        {
            return null;
        }

        var hand = WeakestWith(token.Select(character => character - '0').ToList());
        return hand.Combination == LiarsPokerCombination.Nothing ? null : hand;
    }

    /// <summary>
    /// The shortest text <see cref="Parse"/> reads back as this hand.
    /// </summary>
    public string ToToken()
    {
        if (Combination == LiarsPokerCombination.Nothing)
        {
            return NOTHING_TOKEN;
        }

        var announcedCount = Dice.Count - Kickers.Count + AnnouncedKickers.Count;
        return string.Concat(Dice.Take(announcedCount)
            .Select(value => value.ToString(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The name of the hand in the language <paramref name="getString"/> looks its keys up in.
    /// </summary>
    public string Describe(Func<string, object[], string> getString)
    {
        var name = getString($"liarspoker_hand_{Combination.ToString().ToLowerInvariant()}",
            [.. MainValues.Cast<object>()]);
        if (AnnouncedKickers.Count == 0)
        {
            return name;
        }

        var kickers = AnnouncedKickers.Select(value => getString("liarspoker_hand_kicker", [value]));
        return getString("liarspoker_hand_with_kickers", [name, string.Join(", ", kickers)]);
    }

    private IReadOnlyList<int> FindAnnouncedKickers()
    {
        var mainDice = Dice.Take(Dice.Count - Kickers.Count).ToList();
        for (var i = 0; i < Kickers.Count; i++)
        {
            var announcedKickers = Kickers.Take(i).ToList();
            if (WeakestWith([.. mainDice, .. announcedKickers]) == this)
            {
                return announcedKickers;
            }
        }

        return Kickers;
    }

    private static LiarsPokerHand WeakestWith(IReadOnlyList<int> dice) =>
        HANDS.First(hand => dice.GroupBy(value => value)
            .All(group => hand.Dice.Count(value => value == group.Key) >= group.Count()));

    private static LiarsPokerCombination Classify(List<int> groupSizes, IReadOnlyList<int> dice) =>
        (groupSizes[0], groupSizes.Count) switch
        {
            (5, _) => LiarsPokerCombination.FiveOfAKind,
            (4, _) => LiarsPokerCombination.FourOfAKind,
            (3, 2) => LiarsPokerCombination.FullHouse,
            (3, _) => LiarsPokerCombination.ThreeOfAKind,
            (2, 3) => LiarsPokerCombination.TwoPairs,
            (2, _) => LiarsPokerCombination.Pair,
            // Five different values out of six: they follow each other when the missing one is the 6 or the 1.
            _ when dice[0] == 5 => LiarsPokerCombination.SmallStraight,
            _ when dice[^1] == 2 => LiarsPokerCombination.LargeStraight,
            _ => LiarsPokerCombination.Nothing
        };

    private static List<LiarsPokerHand> BuildHands()
    {
        IEnumerable<int[]> rolls = [[]];
        for (var i = 0; i < LiarsPokerConstants.DICE_COUNT; i++)
        {
            // Each die at least as high as the one before, so every hand comes out once.
            rolls = rolls.SelectMany(roll => Enumerable.Range(1, LiarsPokerConstants.FACE_COUNT)
                    .Where(value => roll.Length == 0 || value >= roll[^1])
                    .Select(value => roll.Append(value).ToArray()))
                .ToList();
        }

        return rolls.Select(roll => new LiarsPokerHand(roll)).OrderBy(hand => hand.Strength).ToList();
    }
}
