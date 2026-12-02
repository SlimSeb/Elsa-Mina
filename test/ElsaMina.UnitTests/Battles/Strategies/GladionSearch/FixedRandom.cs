namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// A Random whose every draw in [0, 1) is the same.
/// </summary>
public sealed class FixedRandom : Random
{
    private readonly double _draw;

    public FixedRandom(double draw)
    {
        _draw = draw;
    }

    public override double NextDouble() => _draw;
}
