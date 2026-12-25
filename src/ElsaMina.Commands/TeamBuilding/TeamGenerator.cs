using ElsaMina.Commands.TeamBuilding.Data;
using ElsaMina.Core.Services.Probabilities;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// The loop around the completion network, port of tools/teambuilder/generate.py (TeamGenerator.fill): give every hidden
/// field its logits plus the usage correction, minus what the rules forbid; draw the field the network is most sure of;
/// start again until nothing is hidden. A set is filled once its species is known.
/// </summary>
public sealed class TeamGenerator : ITeamGenerator
{
    // The players whose teams to imitate
    private const int RATING = 1800;
    private const double SMALLEST_UNIFORM = 1e-300;

    private static readonly TeamField[] DRAWN_FIELDS =
        [TeamField.Species, TeamField.Item, TeamField.Tera, TeamField.Move];

    private readonly ITeamNetworks _networks;
    private readonly ITeamBuilderResources _resources;
    private readonly IRandomService _randomService;

    public TeamGenerator(ITeamNetworks networks, ITeamBuilderResources resources, IRandomService randomService)
    {
        _networks = networks;
        _resources = resources;
        _randomService = randomService;
    }

    private TeamVocabulary Vocabulary => _resources.Vocabulary;
    private TeamBuilderData Data => _resources.Data;

    public GeneratedTeam Fill(IReadOnlyList<TeamSlot> core, double temperature = 1.0)
    {
        var draft = new TeamDraft(core, Vocabulary);
        var month = Vocabulary.MonthId(Data.UsageMonth);
        var rating = Vocabulary.RatingId(RATING);
        while (draft.IsIncomplete)
        {
            var logits = _networks.Complete(draft.Tokens, 1, month, rating);
            draft.Apply(DrawSurest(draft, logits, temperature), Vocabulary);
        }

        return new GeneratedTeam(draft.Slots, draft.LogLikelihood);
    }

    private FieldDraw DrawSurest(TeamDraft draft, float[] logits, double temperature)
    {
        FieldDraw surest = null;
        for (var i = 0; i < TeamVocabulary.POKEMON_COUNT; i++)
        {
            foreach (var field in DRAWN_FIELDS)
            {
                var draw = Draw(draft, i, field, logits, temperature);
                // The first one wins a tie, as in Python
                if (draw != null && (surest == null || draw.Confidence > surest.Confidence))
                {
                    surest = draw;
                }
            }
        }

        return surest;
    }

    private FieldDraw Draw(TeamDraft draft, int pokemon, TeamField field, float[] logits,
        double temperature)
    {
        var (slot, left) = draft.FindHidden(pokemon, field, Vocabulary);
        if (left == 0 || (field != TeamField.Species && draft.Slots[pokemon].Species == null))
        {
            return null;
        }

        var offset = (pokemon * TeamVocabulary.SLOT_COUNT + slot) * Vocabulary.Size;
        var options = field == TeamField.Species ? SpeciesOptions(draft) : SetOptions(draft.Slots[pokemon], field);
        var scores = new List<(int Token, double Score)>();
        foreach (var (token, correction) in options)
        {
            scores.Add((token, (double)logits[offset + token] + correction));
        }

        if (scores.Count == 0)
        {
            // Ditto has no second move
            return new FieldDraw(pokemon, slot, field, null, 0, 0);
        }

        var top = scores.Max(option => option.Score);
        var normalizer = top + Math.Log(scores.Sum(option => Math.Exp(option.Score - top)));
        var (drawn, drawnScore) = Pick(scores, temperature);
        // Hidden moves share one distribution: a sure move among four hidden ones only has a quarter of it
        var confidence = Math.Min(Math.Exp(top - normalizer) * left, 1);
        return new FieldDraw(pokemon, slot, field, drawn, drawnScore - normalizer, confidence);
    }

    private (int Token, double Score) Pick(List<(int Token, double Score)> scores, double temperature)
    {
        // Adding Gumbel noise to scores and keeping the highest draws from their softmax
        return temperature <= 0
            ? scores.MaxBy(option => option.Score)
            : scores.MaxBy(option => option.Score / temperature
                                     - Math.Log(-Math.Log(Math.Max(_randomService.NextDouble(), SMALLEST_UNIFORM))));
    }

    private IEnumerable<KeyValuePair<int, float>> SpeciesOptions(TeamDraft draft)
    {
        var taken = draft.Slots.Where(slot => slot.Species != null)
            .Select(slot => Data.Species[slot.Species].Number).ToHashSet();
        return Data.Species.Values.Where(species => species.IsGenerated && !taken.Contains(species.Number))
            .OrderBy(species => species.Token)
            .Select(species => KeyValuePair.Create((int)species.Token, 0f));
    }

    private IEnumerable<KeyValuePair<int, float>> SetOptions(TeamSlot slot, TeamField field)
    {
        var species = Data.Species[slot.Species];
        return field switch
        {
            TeamField.Tera => species.Teras,
            TeamField.Item => species.Items.Where(option =>
                slot.Moves.TrueForAll(move => Fits(move, Vocabulary.Value(TeamField.Item, option.Key)))),
            _ => species.Moves.Where(option =>
            {
                var move = Vocabulary.Value(TeamField.Move, option.Key);
                return !slot.Moves.Contains(move) && Fits(move, slot.Item);
            })
        };
    }

    private bool Fits(string move, string item) => SetRules.FitsItem(Data, move, item);
}
