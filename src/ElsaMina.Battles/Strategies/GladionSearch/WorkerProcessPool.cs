using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ElsaMina.Logging;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// A few worker processes answering one JSON request per line on stdin with one reply per line on stdout
/// (search_sim.js, gladion-mcts). They start on the first request; one that fails or takes too long is killed and
/// replaced. After a few failures in a row the pool turns itself off until the bot restarts.
/// </summary>
public sealed class WorkerProcessPool : IDisposable
{
    private const int MAX_FAILURES_IN_A_ROW = 5;

    private readonly string _name;
    private readonly string _withoutIt;
    private readonly string _executable;
    private readonly IReadOnlyList<string> _arguments;
    private readonly int _workers;
    private readonly Channel<Process> _idle = Channel.CreateUnbounded<Process>();
    private readonly List<Process> _processes = [];
    private readonly Lock _lock = new();
    private int _started;
    private bool _disposed;
    private volatile bool _failed;
    private int _failuresInARow;

    /// <param name="name">What the workers are, for the logs ("Showdown simulator").</param>
    /// <param name="withoutIt">What the bot does once the pool is off, for the logs.</param>
    /// <param name="executable">The program each worker runs.</param>
    /// <param name="arguments">Its arguments.</param>
    /// <param name="workers">How many workers run at once.</param>
    public WorkerProcessPool(string name, string withoutIt, string executable, IReadOnlyList<string> arguments,
        int workers)
    {
        _name = name;
        _withoutIt = withoutIt;
        _executable = executable;
        _arguments = arguments;
        _workers = workers;
    }

    /// <summary>
    /// Whether the pool turned itself off: its workers could not start, or failed too many times in a row.
    /// </summary>
    public bool HasFailed => _failed;

    /// <summary>
    /// A worker's reply to <paramref name="request"/>, read as <typeparamref name="TReply"/>. Throws when no reply
    /// comes within <paramref name="timeout"/>, when it can't be read, or when <paramref name="errorOf"/> finds an
    /// error in it; the worker is then replaced. Only those count toward turning the pool off, not the caller's
    /// cancellation.
    /// </summary>
    public async Task<TReply> RequestAsync<TReply>(JsonObject request, TimeSpan timeout, Func<TReply, string> errorOf,
        CancellationToken cancellationToken = default) where TReply : class
    {
        StartWorkers();
        var process = await _idle.Reader.ReadAsync(cancellationToken);
        try
        {
            using var replyTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            replyTimeout.CancelAfter(timeout);
            await process.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), replyTimeout.Token);
            await process.StandardInput.FlushAsync(replyTimeout.Token);
            var line = await process.StandardOutput.ReadLineAsync(replyTimeout.Token)
                       ?? throw new InvalidOperationException($"The {_name} closed its output");
            var reply = JsonSerializer.Deserialize<TReply>(line)
                        ?? throw new InvalidOperationException($"Empty {_name} reply");
            if (errorOf(reply) is { } error)
            {
                throw new InvalidOperationException($"{_name} error: {error}");
            }

            _idle.Writer.TryWrite(process);
            Interlocked.Exchange(ref _failuresInARow, 0);
            return reply;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The caller gave up (the battle or the decision is over): the worker is still busy with the request, so it
            // is replaced, but it did nothing wrong
            Replace(process);
            throw;
        }
        catch
        {
            // Its output may be out of step with its input now: replace it
            Replace(process);
            if (Interlocked.Increment(ref _failuresInARow) >= MAX_FAILURES_IN_A_ROW && !_failed)
            {
                _failed = true;
                Log.Warning("The {Name} failed {Count} times in a row; {WithoutIt}", _name, MAX_FAILURES_IN_A_ROW,
                    _withoutIt);
            }

            throw;
        }
    }

    private void StartWorkers()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

        try
        {
            for (var i = 0; i < _workers; i++)
            {
                _idle.Writer.TryWrite(Start());
            }
        }
        catch (Exception exception)
        {
            // The program is missing or broken: the pool stays off until the bot restarts
            _failed = true;
            Log.Warning(exception, "Could not start the {Name} ({Executable}); {WithoutIt}", _name, _executable,
                _withoutIt);
            throw;
        }
    }

    private Process Start()
    {
        var startInfo = new ProcessStartInfo(_executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in _arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = Process.Start(startInfo)
                      ?? throw new InvalidOperationException($"Could not start {_executable}");
        process.ErrorDataReceived += (_, args) =>
        {
            if (!string.IsNullOrEmpty(args.Data))
            {
                Log.Warning("{Name}: {Line}", _name, args.Data);
            }
        };
        process.BeginErrorReadLine();
        lock (_lock)
        {
            _processes.Add(process);
        }

        return process;
    }

    private void Replace(Process process)
    {
        Kill(process);
        lock (_lock)
        {
            _processes.Remove(process);
            if (_disposed)
            {
                return;
            }
        }

        try
        {
            _idle.Writer.TryWrite(Start());
        }
        catch (Exception exception)
        {
            Log.Warning(exception, "Could not restart the {Name}", _name);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException)
        {
            // Already gone
        }

        process.Dispose();
    }

    public void Dispose()
    {
        List<Process> processes;
        lock (_lock)
        {
            _disposed = true;
            processes = [.._processes];
            _processes.Clear();
        }

        _idle.Writer.TryComplete();
        foreach (var process in processes)
        {
            Kill(process);
        }
    }
}
