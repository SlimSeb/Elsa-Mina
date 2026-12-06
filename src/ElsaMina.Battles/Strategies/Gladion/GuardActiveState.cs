namespace ElsaMina.Battles.Strategies.Gladion;

/// <summary>
/// What <see cref="GladionActionGuard"/> knows about our active Pokémon when it vetoes moves: its condition from the
/// request, its boosts and volatiles from the tracker (poke-env's, so that analyze_replays.py reads the same ones).
/// </summary>
public sealed record GuardActiveState
{
    public bool AtFullHp { get; init; }
    public bool Asleep { get; init; }

    /// <summary>A status a move like Take Heart cures when it moves (burn, paralysis, poison).</summary>
    public bool CurableStatus { get; init; }

    /// <summary>Its boosts, null when the tracker has no active Pokémon.</summary>
    public IReadOnlyDictionary<string, int> Boosts { get; init; }

    public bool HasSubstitute { get; init; }
    public bool WishPending { get; init; }
}
