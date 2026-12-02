using System.Text.Json.Nodes;

namespace ElsaMina.Battles.Strategies.GladionSearch;

/// <summary>
/// One side's active Pokémon while <see cref="MoveLocks"/> reads the lines: its last move, whether it moved this
/// turn, and its Encore / Disable with the move and the end-of-turns left.
/// </summary>
public sealed class SideLocks
{
    private readonly Dictionary<string, (string Move, int Turns)> _locks = [];

    public string LastMove { get; set; }
    public bool MovedThisTurn { get; set; }

    public void Start(string effect, string move, int turns) => _locks[effect] = (move, turns);

    public void End(string effect) => _locks.Remove(effect);

    /// <summary>
    /// A |turn| line: one end-of-turn has passed.
    /// </summary>
    public void EndTurn()
    {
        MovedThisTurn = false;
        foreach (var effect in _locks.Keys.ToList())
        {
            var (move, turns) = _locks[effect];
            if (turns <= 1)
            {
                _locks.Remove(effect);
            }
            else
            {
                _locks[effect] = (move, turns - 1);
            }
        }
    }

    /// <summary>
    /// The Pokémon left the field (switched out, dragged out, fainted): its volatiles and last move go with it.
    /// </summary>
    public void Leave()
    {
        _locks.Clear();
        LastMove = null;
    }

    public JsonArray ToJson()
    {
        var volatiles = new JsonArray();
        foreach (var (effect, (move, turns)) in _locks.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            volatiles.Add(new JsonObject { ["id"] = effect, ["move"] = move, ["turns"] = turns });
        }

        return volatiles;
    }
}
