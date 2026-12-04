using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// search_sim.js's answer to one request, with the determinizations' states when the request asked for them
/// ("export", for the deep search's engine).
/// </summary>
public sealed record SimulationReply(
    [property: JsonPropertyName("determinizations")] List<SimulationDeterminization> Determinizations,
    [property: JsonPropertyName("error")] string Error,
    [property: JsonPropertyName("states")] List<JsonObject> States = null);
