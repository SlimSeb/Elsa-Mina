using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;

namespace ElsaMina.BattleAssistant;

/// <summary>
/// One Gladion model the server loaded, with the encoder of the observation it was trained on.
/// </summary>
/// <param name="Strategy">The model's strategy (GladionV1_1_22M).</param>
public sealed record GladionNetwork(BattleDecisionStrategy Strategy, IGladionModel Model, IGladionEncoder Encoder)
{
    /// <summary>The model's strategy name ("gladionv1.1-22m").</summary>
    public string Name => Strategy.GetName();
}
