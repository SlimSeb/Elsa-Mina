using System.Text.Json.Nodes;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// poke-engine's MCTS (tools/gladion/mcts, gladion-mcts) on the determinizations search_sim.js exports: the deep search's
/// engine.
/// </summary>
public interface IMctsEngine
{
    /// <summary>
    /// Whether the engine is configured and installed.
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// The engine's reply to <paramref name="request"/> (tools/gladion/mcts/src/protocol.rs: the states, our candidates,
    /// the time or iterations per state, the seed, the threads and the tera penalty). Throws when no reply comes within
    /// <paramref name="timeout"/> or the request can't be read.
    /// </summary>
    Task<MctsReply> SearchAsync(JsonObject request, TimeSpan timeout, CancellationToken cancellationToken = default);
}
