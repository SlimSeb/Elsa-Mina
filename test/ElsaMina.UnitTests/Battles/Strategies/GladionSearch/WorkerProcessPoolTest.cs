using System.Text.Json.Nodes;
using ElsaMina.Battles.Strategies.GladionSearch;

namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// The worker processes behind the simulator and the engine, played by small shell scripts.
/// </summary>
public class WorkerProcessPoolTest
{
    private const string SHELL = "/bin/sh";
    private const string ANSWERS = """while read line; do echo '{"results": [], "error": null}'; done""";
    private const string REFUSES = """while read line; do echo '{"error": "bad request"}'; done""";
    private const string REFUSES_COUNTING = """
                                            count=0
                                            while read line; do
                                              count=$((count + 1))
                                              echo "{\"error\": \"bad request $count\"}"
                                            done
                                            """;
    private const string CRASHES = "read line; exit 1";
    private const string HANGS = "read line; exec sleep 30";
    private static readonly TimeSpan TIMEOUT = TimeSpan.FromSeconds(5);

    private WorkerProcessPool _pool;

    [SetUp]
    public void SetUp()
    {
        Assume.That(File.Exists(SHELL), "needs a POSIX shell");
    }

    [TearDown]
    public void TearDown()
    {
        _pool?.Dispose();
    }

    private void Pool(string script, string executable = SHELL) =>
        _pool = new WorkerProcessPool("test worker", "the test goes on", executable, ["-c", script], 1);

    private Task<MctsReply> RequestAsync(TimeSpan timeout) =>
        _pool.RequestAsync<MctsReply>(new JsonObject { ["id"] = 1 }, timeout, reply => reply.Error);

    [Test]
    public async Task Test_RequestAsync_ShouldReadTheWorkersReply()
    {
        // Arrange
        Pool(ANSWERS);

        // Act
        var first = await RequestAsync(TIMEOUT);
        var second = await RequestAsync(TIMEOUT);

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(first.Results, Is.Empty);
            Assert.That(second.Results, Is.Empty);
            Assert.That(_pool.HasFailed, Is.False);
        }
    }

    [Test]
    public void Test_RequestAsync_ShouldGiveUpOnTheWorker_WhenItTakesTooLong()
    {
        // Arrange
        Pool(HANGS);

        // Act & Assert
        Assert.That(() => RequestAsync(TimeSpan.FromMilliseconds(200)), Throws.InstanceOf<OperationCanceledException>());
    }

    [Test]
    public async Task Test_RequestAsync_ShouldTurnItselfOff_AfterFiveFailuresInARow()
    {
        // Arrange
        Pool(CRASHES);
        var failedBeforeTheFifth = false;

        // Act
        for (var i = 0; i < 5; i++)
        {
            failedBeforeTheFifth |= _pool.HasFailed;
            try
            {
                await RequestAsync(TIMEOUT);
            }
            catch (InvalidOperationException)
            {
                // Expected: every worker exits without answering
            }
        }

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failedBeforeTheFifth, Is.False);
            Assert.That(_pool.HasFailed, Is.True);
        }
    }

    [Test]
    public async Task Test_RequestAsync_ShouldStayOnWithTheSameWorker_WhenItRefusesFiveRequestsInARow()
    {
        // Arrange
        Pool(REFUSES_COUNTING);
        var errors = new List<string>();

        // Act
        for (var i = 0; i < 5; i++)
        {
            try
            {
                await RequestAsync(TIMEOUT);
            }
            catch (InvalidOperationException exception)
            {
                errors.Add(exception.Message);
            }
        }

        // Assert: the 5th refusal came from the worker that refused the first four
        using (Assert.EnterMultipleScope())
        {
            Assert.That(errors, Has.Count.EqualTo(5));
            Assert.That(errors[^1], Does.EndWith("bad request 5"));
            Assert.That(_pool.HasFailed, Is.False);
        }
    }

    [Test]
    public async Task Test_RequestAsync_ShouldStayOn_WhenTheCallerCancelsFiveTimesInARow()
    {
        // Arrange
        Pool(HANGS);
        var cancelled = 0;

        // Act
        for (var i = 0; i < 5; i++)
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
            try
            {
                await _pool.RequestAsync<MctsReply>(new JsonObject { ["id"] = 1 }, TIMEOUT, reply => reply.Error,
                    cancellation.Token);
            }
            catch (OperationCanceledException)
            {
                cancelled++;
            }
        }

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(cancelled, Is.EqualTo(5));
            Assert.That(_pool.HasFailed, Is.False);
        }
    }

    [Test]
    public void Test_RequestAsync_ShouldReportTheWorkersError()
    {
        // Arrange
        Pool(REFUSES);

        // Act & Assert
        Assert.That(() => RequestAsync(TIMEOUT),
            Throws.InstanceOf<InvalidOperationException>().With.Message.Contains("bad request"));
    }

    [Test]
    public void Test_RequestAsync_ShouldTurnItselfOff_WhenTheProgramCannotStart()
    {
        // Arrange
        Pool(ANSWERS, "/nonexistent/worker");

        // Act & Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(() => RequestAsync(TIMEOUT), Throws.Exception);
            Assert.That(_pool.HasFailed, Is.True);
        }
    }
}
