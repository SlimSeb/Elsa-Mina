using ElsaMina.Commands.Games.LiarsPoker;

namespace ElsaMina.UnitTests.Commands.Games.LiarsPoker;

[TestFixture]
public class LiarsPokerHandTest
{
    private static LiarsPokerHand Hand(string dice) => LiarsPokerHand.FromDice(dice.Select(face => face - '0'));

    [TestCase("16354", LiarsPokerCombination.Nothing)]
    [TestCase("44362", LiarsPokerCombination.Pair)]
    [TestCase("11335", LiarsPokerCombination.TwoPairs)]
    [TestCase("22214", LiarsPokerCombination.ThreeOfAKind)]
    [TestCase("12345", LiarsPokerCombination.SmallStraight)]
    [TestCase("62345", LiarsPokerCombination.LargeStraight)]
    [TestCase("11144", LiarsPokerCombination.FullHouse)]
    [TestCase("33331", LiarsPokerCombination.FourOfAKind)]
    [TestCase("55555", LiarsPokerCombination.FiveOfAKind)]
    public void Test_FromDice_ShouldFindTheCombination(string dice, LiarsPokerCombination expected)
    {
        Assert.That(Hand(dice).Combination, Is.EqualTo(expected));
    }

    /// <summary>
    /// The order of the rules, with the ties the rules settle by example: "three 2s with a 5" beats
    /// "three 2s with a 4", which beats a plain "three 2s".
    /// </summary>
    [Test]
    public void Test_Strength_ShouldFollowTheOrderOfTheRules()
    {
        string[] weakestFirst =
        [
            "12346", "11234", "33124", "33125", "33145", "44123", "22113", "55331", "66112", "22213", "22214",
            "22215", "33312", "12345", "23456", "11122", "11166", "22211", "44422", "11112", "11113", "33331",
            "11111", "66666"
        ];

        var strengths = weakestFirst.Select(dice => Hand(dice).Strength).ToList();

        Assert.That(strengths, Is.Ordered.Ascending.And.Unique);
    }

    [TestCase("11", "11234")]
    [TestCase("222", "22213")]
    [TestCase("2225", "22251")]
    [TestCase("11122", "11122")]
    [TestCase("44422", "44422")]
    [TestCase("3355", "33551")]
    [TestCase("6666", "66661")]
    [TestCase("54321", "12345")]
    [TestCase(" 333 5 ", "33351")]
    [TestCase("0", "12346")]
    public void Test_Parse_ShouldFillInTheWeakestDice(string text, string expectedDice)
    {
        Assert.That(LiarsPokerHand.Parse(text), Is.SameAs(Hand(expectedDice)));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("3")]
    [TestCase("1234")]
    [TestCase("37")]
    [TestCase("333333")]
    [TestCase("pair")]
    public void Test_Parse_ShouldReturnNull_WhenTheTextAnnouncesNoHand(string text)
    {
        Assert.That(LiarsPokerHand.Parse(text), Is.Null);
    }

    [Test]
    public void Test_ToToken_ShouldBeReadBackAsTheSameHand_ForEveryHand()
    {
        var hands = LiarsPokerHand.Above(null).Append(LiarsPokerHand.Nothing).ToList();

        using (Assert.EnterMultipleScope())
        {
            // 252 different rolls, four of which are nothing: 1 2 3 4 6, 1 2 3 5 6, 1 2 4 5 6 and 1 3 4 5 6.
            Assert.That(hands, Has.Count.EqualTo(249));
            foreach (var hand in hands)
            {
                Assert.That(LiarsPokerHand.Parse(hand.ToToken()), Is.SameAs(hand));
            }
        }
    }

    [TestCase("33124", "33")]
    [TestCase("33125", "335")]
    [TestCase("33145", "3354")]
    [TestCase("33245", "33542")]
    [TestCase("44422", "44422")]
    [TestCase("12345", "54321")]
    public void Test_ToToken_ShouldOnlyKeepTheDiceWorthSaying(string dice, string expectedToken)
    {
        Assert.That(Hand(dice).ToToken(), Is.EqualTo(expectedToken));
    }

    [Test]
    public void Test_Above_ShouldStartRightOverTheHand()
    {
        using (Assert.EnterMultipleScope())
        {
            Assert.That(LiarsPokerHand.Above(LiarsPokerHand.Nothing).First(), Is.SameAs(LiarsPokerHand.Parse("11")));
            Assert.That(LiarsPokerHand.Above(LiarsPokerHand.Parse("33")).First(),
                Is.SameAs(LiarsPokerHand.Parse("335")));
            Assert.That(LiarsPokerHand.Above(LiarsPokerHand.Parse("23456")).First(),
                Is.SameAs(LiarsPokerHand.Parse("11122")));
            Assert.That(LiarsPokerHand.Above(LiarsPokerHand.Highest), Is.Empty);
        }
    }

    [TestCase("33124", "pair(3)")]
    [TestCase("33125", "pair(3) + 5")]
    [TestCase("33145", "pair(3) + 5, 4")]
    [TestCase("22444", "fullhouse(4,2)")]
    [TestCase("12345", "smallstraight()")]
    [TestCase("13456", "nothing()")]
    public void Test_Describe_ShouldNameTheHandAndTheDiceWorthSaying(string dice, string expected)
    {
        var description = Hand(dice).Describe((key, arguments) => key switch
        {
            "liarspoker_hand_kicker" => $"{arguments[0]}",
            "liarspoker_hand_with_kickers" => $"{arguments[0]} + {arguments[1]}",
            _ => $"{key["liarspoker_hand_".Length..]}({string.Join(",", arguments)})"
        });

        Assert.That(description, Is.EqualTo(expected));
    }
}
