namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// A team being filled in, as tokens for the network and as ids for the rules.
/// </summary>
public sealed class TeamDraft
{
    private readonly long _maskToken;

    public TeamDraft(IReadOnlyList<TeamSlot> core, TeamVocabulary vocabulary)
    {
        _maskToken = vocabulary.MaskToken;
        Slots = core.Select(slot => slot.Copy())
            .Concat(Enumerable.Range(0, TeamVocabulary.POKEMON_COUNT - core.Count).Select(_ => new TeamSlot()))
            .ToList();
        Tokens = vocabulary.Encode(Slots);
        for (var i = 0; i < Tokens.Length; i++)
        {
            if (IsAbility(i))
            {
                Tokens[i] = vocabulary.Token(TeamField.Ability, Slots[i / TeamVocabulary.SLOT_COUNT].Ability);
            }

            if (Tokens[i] == vocabulary.UnknownToken)
            {
                Tokens[i] = _maskToken;
            }
        }
    }

    public List<TeamSlot> Slots { get; }
    public long[] Tokens { get; }
    public double LogLikelihood { get; private set; }

    /// <summary>
    /// Abilities are not drawn, but stay hidden as in training: "unknown" would tell the network that they never showed in
    /// battle, which rules out the Pokémon that announce theirs (Zamazenta, Kyurem, Kingambit).
    /// </summary>
    public bool IsIncomplete => Tokens.Index().Any(token => token.Item == _maskToken && !IsAbility(token.Index));

    /// <summary>
    /// The first hidden slot of a Pokémon's field, and how many are hidden (up to four for the moves).
    /// </summary>
    public (int Slot, int Left) FindHidden(int pokemon, TeamField field, TeamVocabulary vocabulary)
    {
        var first = (int)field;
        var length = field == TeamField.Move ? TeamVocabulary.MOVE_COUNT : 1;
        var own = Tokens.AsSpan(pokemon * TeamVocabulary.SLOT_COUNT + first, length);
        return (first + Math.Max(0, own.IndexOf(vocabulary.MaskToken)), own.Count(vocabulary.MaskToken));
    }

    public void Apply(FieldDraw draw, TeamVocabulary vocabulary)
    {
        var index = draw.Pokemon * TeamVocabulary.SLOT_COUNT + draw.Slot;
        if (draw.Token is not { } token)
        {
            Tokens[index] = vocabulary.UnknownToken;
            return;
        }

        Tokens[index] = token;
        LogLikelihood += draw.LogProbability;
        var value = vocabulary.Value(draw.Field, token);
        var slot = Slots[draw.Pokemon];
        switch (draw.Field)
        {
            case TeamField.Species:
                slot.Species = value;
                break;
            case TeamField.Item:
                slot.Item = value;
                break;
            case TeamField.Tera:
                slot.Tera = value;
                break;
            default:
                slot.Moves.Add(value);
                break;
        }
    }

    private static bool IsAbility(int index) => index % TeamVocabulary.SLOT_COUNT == (int)TeamField.Ability;
}
