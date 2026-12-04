using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The deep search's arithmetic, as tools/gladion/tests/test_deep_search.py checks deep_search.py's.
/// </summary>
public class DeepSearchScoresTest
{
    private const double TOLERANCE = 1e-9;
    private const double MARGIN = 0.02;
    private static readonly double[] HALF_AND_HALF = [0.5, 0.5, 0.0];
    private static readonly double[] BY_VISITS = [0.25, 0.75, 0.0];

    private static MctsStateResult Searched(params (long Visits, double Score)?[] rows) =>
        new(1000, 10, rows.Select(row => row is { } searched
            ? new MctsOptionResult(null, searched.Visits, searched.Score)
            : null).ToList(), [], null);

    [Test]
    public void Test_Score_ShouldAverageTheMappedMeansOverTheStatesThatSearchedEachCandidate()
    {
        // Arrange: the second state never played the second candidate, the third failed, the fourth has a row too few
        var results = new List<MctsStateResult>
        {
            Searched((900, 0.75), (100, 0.25)),
            Searched((1000, 0.5), null),
            new(0, 0, null, null, "unknown item: scopelens"),
            Searched((10, 1.0))
        };

        // Act
        var (scores, shares, searched) = DeepSearchScores.Score(results, 2);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(searched, Is.EqualTo(2));
            Assert.That(scores[0], Is.EqualTo((0.5 + 0.0) / 2).Within(TOLERANCE));
            Assert.That(scores[1], Is.EqualTo(-0.5).Within(TOLERANCE));
            Assert.That(shares[0], Is.EqualTo((0.9 + 1.0) / 2).Within(TOLERANCE));
            Assert.That(shares[1], Is.EqualTo(0.1 / 2).Within(TOLERANCE));
        }
    }

    [Test]
    public void Test_Score_ShouldGiveNoScore_WhenNoStateSearched()
    {
        // Act
        var (scores, shares, searched) = DeepSearchScores.Score([new MctsStateResult(0, 0, null, null, "x")], 2);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(searched, Is.Zero);
            Assert.That(scores, Has.All.NaN);
            Assert.That(shares, Has.All.Zero);
        }
    }

    [Test]
    public void Test_Tiebreak_ShouldLetTheOneTurnScoreDecideAmongTheTiedCandidatesOnly()
    {
        // Arrange: the first two within the margin of the best deep score, the third not
        double[] deep = [0.30, 0.31, 0.10];
        double[] shallow = [0.5, 0.2, 0.9];

        // Act
        var combined = DeepSearchScores.Tiebreak(deep, shallow, MARGIN);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(combined[0], Is.EqualTo(0.5));
            Assert.That(combined[1], Is.EqualTo(0.2));
            Assert.That(combined[2], Is.NaN);
            Assert.That(CandidatePicker.Best(combined), Is.Zero);
        }
    }

    [Test]
    public void Test_Tiebreak_ShouldRankATiedCandidateWithoutAOneTurnScoreBelowTheOthers()
    {
        // Act
        var combined = DeepSearchScores.Tiebreak([0.31, 0.30], [double.NaN, -0.4], MARGIN);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(combined[0], Is.LessThan(combined[1]));
            Assert.That(CandidatePicker.Best(combined), Is.EqualTo(1));
        }
    }

    [Test]
    public void Test_Tiebreak_ShouldScoreNothing_WhenNoCandidateHasADeepScore()
    {
        // Act
        var combined = DeepSearchScores.Tiebreak([double.NaN, double.NaN], [0.1, 0.2], MARGIN);

        // Assert
        Assert.That(CandidatePicker.Best(combined), Is.Null);
    }

    [Test]
    public void Test_Mix_ShouldBeTheOneTurnMixOverTheTiedCandidates()
    {
        // Act
        var mix = DeepSearchScores.Mix([0.30, 0.31, 0.10], [0.2, 0.3, 0.5], [0.25, 0.25, 0.5], MARGIN);

        // Assert
        Assert.That(mix, Is.EqualTo(HALF_AND_HALF).Within(TOLERANCE));
    }

    [Test]
    public void Test_Mix_ShouldFallBackOnTheVisitShares_WhenTheOneTurnMixGivesTheTiedCandidatesNothing()
    {
        // Act
        var mix = DeepSearchScores.Mix([0.30, 0.31, 0.10], [0.1, 0.3, 0.6], [0.0, 0.0, 1.0], MARGIN);

        // Assert
        Assert.That(mix, Is.EqualTo(BY_VISITS).Within(TOLERANCE));
    }
}
