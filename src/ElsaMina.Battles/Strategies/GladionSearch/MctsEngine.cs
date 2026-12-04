using System.Text.Json.Nodes;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// A few gladion-mcts processes (the binary at <see cref="IBattlesConfiguration.MctsEnginePath"/>, built from
/// tools/gladion/mcts), in a <see cref="WorkerProcessPool"/>: they start on the first request, one that fails or takes
/// too long is replaced, and after a few failures in a row the engine turns itself off until the bot restarts (the deep
/// search variants then play the one-turn search's choice).
/// </summary>
public sealed class MctsEngine : IMctsEngine, IDisposable
{
    private const int WORKERS = 2;

    private readonly string _path;
    private readonly WorkerProcessPool _workers;
    private int _lastId;

    public MctsEngine(IBattlesConfiguration configuration)
    {
        _path = ResolvePath(configuration.MctsEnginePath);
        _workers = new WorkerProcessPool("gladion-mcts engine", "Gladion plays without the deep search", _path, [],
            WORKERS);
    }

    public bool IsAvailable => !_workers.HasFailed && !string.IsNullOrWhiteSpace(_path) && File.Exists(_path);

    public Task<MctsReply> SearchAsync(JsonObject request, TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        // The engine echoes the request's id (required by its protocol)
        request["id"] = Interlocked.Increment(ref _lastId);
        return _workers.RequestAsync<MctsReply>(request, timeout, reply => reply.Error, cancellationToken);
    }

    /// <summary>
    /// The configured path, a relative one taken from the bot's directory (the deployment ships the binary in it).
    /// </summary>
    private static string ResolvePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        return Path.IsPathRooted(path) ? path : Path.Join(AppContext.BaseDirectory, path);
    }

    public void Dispose() => _workers.Dispose();
}
