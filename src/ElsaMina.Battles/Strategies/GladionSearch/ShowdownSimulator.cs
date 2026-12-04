using System.Text.Json.Nodes;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// A few Node processes running search_sim.js (copied next to the bot from tools/gladion) on the configured
/// pokemon-showdown package (<see cref="WorkerProcessPool"/>: they start on the first request, one that fails or takes
/// too long is replaced, and after a few failures in a row the simulator turns itself off until the bot restarts: the
/// models then play without search).
/// </summary>
public sealed class ShowdownSimulator : IShowdownSimulator, IDisposable
{
    private const int WORKERS = 2;
    private const string DEFAULT_NODE = "node";
    private static readonly TimeSpan REPLY_TIMEOUT = TimeSpan.FromSeconds(10);

    private readonly string _showdownDirectory;
    private readonly string _scriptPath;
    private readonly WorkerProcessPool _workers;

    public ShowdownSimulator(IBattlesConfiguration configuration)
    {
        var nodePath = string.IsNullOrWhiteSpace(configuration.NodePath) ? DEFAULT_NODE : configuration.NodePath;
        _showdownDirectory = configuration.ShowdownDirectory ?? "";
        _scriptPath = Path.Join(AppContext.BaseDirectory, "Search", "search_sim.js");
        _workers = new WorkerProcessPool("Showdown simulator", "Gladion plays without search", nodePath,
            [_scriptPath, _showdownDirectory], WORKERS);
    }

    public bool IsAvailable => !_workers.HasFailed && !string.IsNullOrWhiteSpace(_showdownDirectory) &&
                               Directory.Exists(Path.Join(_showdownDirectory, "dist", "sim")) &&
                               File.Exists(_scriptPath);

    public Task<SimulationReply> SimulateAsync(JsonObject request, CancellationToken cancellationToken = default) =>
        _workers.RequestAsync<SimulationReply>(request, REPLY_TIMEOUT, reply => reply.Error, cancellationToken);

    public void Dispose() => _workers.Dispose();
}
