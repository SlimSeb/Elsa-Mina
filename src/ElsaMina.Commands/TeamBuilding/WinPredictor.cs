namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// The win predictor of tools/teambuilder/win_model.py. Teams alone decide little between two players: chances stay
/// close to 50%, which is why an estimate also says how a team ranks among those people play.
/// </summary>
public sealed class WinPredictor : IWinPredictor
{
    private const int BATCH_SIZE = 16;

    private readonly ITeamNetworks _networks;
    private readonly ITeamBuilderResources _resources;
    private readonly Lazy<float[]> _opponents;

    public WinPredictor(ITeamNetworks networks, ITeamBuilderResources resources)
    {
        _networks = networks;
        _resources = resources;
        _opponents = new Lazy<float[]>(() =>
            Encode(resources.Data.Opponents.Select(opponent => opponent.Tokens).ToList()));
    }

    public WinEstimate Estimate(IReadOnlyList<TeamSlot> team)
    {
        var references = _resources.Data.Opponents;
        var encoded = Encode([_resources.Vocabulary.Encode(team)]);
        var repeated = Enumerable.Repeat(encoded, references.Count).SelectMany(values => values).ToArray();
        var chance = _networks.Compare(repeated, _opponents.Value, references.Count).Average();
        var beaten = references.Count(reference => reference.WinChance < chance);
        return new WinEstimate(chance, (double)beaten / references.Count);
    }

    public double Compare(IReadOnlyList<TeamSlot> team, IReadOnlyList<TeamSlot> opponent)
    {
        var vocabulary = _resources.Vocabulary;
        return _networks.Compare(Encode([vocabulary.Encode(team)]), Encode([vocabulary.Encode(opponent)]), 1)[0];
    }

    /// <summary>
    /// In small batches: the server has little memory to spare.
    /// </summary>
    private float[] Encode(List<long[]> teams) => teams.Chunk(BATCH_SIZE)
        .SelectMany(batch => _networks.EncodeTeams(batch.SelectMany(tokens => tokens).ToArray(), batch.Length))
        .ToArray();
}
