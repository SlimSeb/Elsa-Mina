using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

public class CandidatePickerTest
{
    [Test]
    public void Test_Best_ShouldSkipMissingScoresAndKeepTheFirstOfEqualOnes()
    {
        // Act & Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CandidatePicker.Best([double.NaN, 0.4, 0.4, 0.1]), Is.EqualTo(1));
            Assert.That(CandidatePicker.Best([double.NaN, double.NaN]), Is.Null);
        }
    }

    [Test]
    [TestCase(0.1, 0)]
    [TestCase(0.7, 2)]
    public void Test_Draw_ShouldLeaveOutTheCandidatesUnderTheFloor(double draw, int expected)
    {
        // Act: the second candidate is under the floor, the draw spreads over the others' 0.4 + 0.55
        var drawn = CandidatePicker.Draw([0.4, 0.05, 0.55], 0.1, new FixedRandom(draw));

        // Assert
        Assert.That(drawn, Is.EqualTo(expected));
    }

    [Test]
    public void Test_Draw_ShouldDrawNothing_WhenEveryCandidateIsUnderTheFloor()
    {
        // Act & Assert
        Assert.That(CandidatePicker.Draw([0.05, 0.05], 0.1, new FixedRandom(0.5)), Is.Null);
    }
}
