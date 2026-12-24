using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ElsaMina.Core.Services.Telemetry;
using ElsaMina.Logging;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// A few worker processes answering one JSON request per line on stdin with one reply per line on stdout
/// (search_sim.js, gladion-mcts). They start on the first request; one that fails or takes too long is killed and
/// replaced. After a few failures in a row the pool turns itself off until the bot restarts. A reply that reports an
/// error is not a failure: the worker refused that request and stays.
/// </summary>
public sealed class WorkerProcessPool : IDisposable
{
    private const int MAX_FAILURES_IN_A_ROW = 5;

    // Static: the battle assistant builds the pools without the bot's services
    private static readonly ActivitySource ACTIVITY_SOURCE = new(TelemetryService.ACTIVITY_SOURCE_NAME);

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
    /// comes within <paramref name="timeout"/> or when it can't be read: the worker is then replaced, and only those
    /// failures count toward turning the pool off, not the caller's cancellation. Also throws when
    /// <paramref name="errorOf"/> finds an error in the reply, but the worker answered in step: it refused that request
    /// (an old generation's move the gen 9 simulator doesn't know...), so it stays, and the pool stays on.
    /// </summary>
    public async Task<TReply> RequestAsync<TReply>(JsonObject request, TimeSpan timeout, Func<TReply, string> errorOf,
        CancellationToken cancellationToken = default) where TReply : class
    {
        using var activity = ACTIVITY_SOURCE.StartActivity("battle.search.request");
        activity?.SetTag("worker", _name);
        try
        {
            return await SendAsync(request, timeout, errorOf, cancellationToken);
        }
        catch (Exception exception)
        {
            activity?.SetStatus(ActivityStatusCode.Error, exception.Message);
            throw;
        }
    }

    private async Task<TReply> SendAsync<TReply>(JsonObject request, TimeSpan timeout, Func<TReply, string> errorOf,
        CancellationToken cancellationToken) where TReply : class
    {
        StartWorkers();
        var process = await _idle.Reader.ReadAsync(cancellationToken);
        TReply reply;
        try
        {
            using var replyTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            replyTimeout.CancelAfter(timeout);
            await process.StandardInput.WriteLineAsync(request.ToJsonString().AsMemory(), replyTimeout.Token);
            await process.StandardInput.FlushAsync(replyTimeout.Token);
            var line = await process.StandardOutput.ReadLineAsync(replyTimeout.Token)
                       ?? throw new InvalidOperationException($"The {_name} closed its output");
            reply = JsonSerializer.Deserialize<TReply>(line)
                    ?? throw new InvalidOperationException($"Empty {_name} reply");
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
                Log.Error("The {Name} failed {Count} times in a row and is off until the bot restarts; {WithoutIt}",
                    _name, MAX_FAILURES_IN_A_ROW, _withoutIt);
            }

            throw;
        }

        _idle.Writer.TryWrite(process);
        Interlocked.Exchange(ref _failuresInARow, 0);
        if (errorOf(reply) is { } error)
        {
            throw new InvalidOperationException($"{_name} error: {error}");
        }

        return reply;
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
            Log.Error(exception, "Could not start the {Name} ({Executable}), off until the bot restarts; {WithoutIt}",
                _name, _executable, _withoutIt);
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
