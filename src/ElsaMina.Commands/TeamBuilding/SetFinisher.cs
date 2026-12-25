using System.Globalization;
using ElsaMina.Commands.TeamBuilding.Data;
using ElsaMina.Core.Services.Probabilities;
using ElsaMina.Core.Services.Teams;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// What battles never show (EVs, nature, IVs) or misreport (the ability) comes from the closest Smogon analysis set, else
/// from usage. Port of tools/teambuilder/generate.py's SpreadFinder and baseline.py's finish_set.
/// </summary>
public sealed class SetFinisher : ISetFinisher
{
    private const int SHARED_MOVES = 2;
    private const double ITEM_BONUS = 1.5;
    private const double TERA_BONUS = 0.5;
    private const double ABILITY_FLOOR = 0.01;
    private const int PERFECT_VALUE = 31;
    private const int LEVEL = 100;

    private static readonly SetSpread SPECIAL_SPREAD = new("Timid", [0, 0, 4, 252, 0, 252], null, []);
    private static readonly SetSpread PHYSICAL_SPREAD = new("Jolly", [0, 252, 4, 0, 0, 252], null, []);

    private readonly ITeamBuilderResources _resources;
    private readonly IRandomService _randomService;

    public SetFinisher(ITeamBuilderResources resources, IRandomService randomService)
    {
        _resources = resources;
        _randomService = randomService;
    }

    private TeamBuilderData Data => _resources.Data;

    public PokemonSet Finish(TeamSlot slot)
    {
        var species = Data.Species[slot.Species];
        var spread = FindAnalysisSpread(slot) ?? DrawUsageSpread(slot, species);
        var ability = slot.Ability ?? DrawAbility(species, spread.Abilities);
        // What the rules force may never have been revealed in a battle: the networks can lack it
        var item = slot.Item ?? species.RequiredItem;
        var tera = slot.Tera ?? species.RequiredTera;
        return new PokemonSet
        {
            Species = species.Name,
            Item = item == null ? null : Data.Items[item].Name,
            Ability = Data.Abilities[ability],
            TeraType = tera == null ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(tera),
            Nature = spread.Nature,
            Level = LEVEL,
            EffortValues = ToStats(spread.EffortValues),
            IndividualValues = ToStats(GetIndividualValues(slot, species, spread)),
            Moves = slot.Moves.Select(move => Data.Moves[move].Name).ToList()
        };
    }

    public SetSpread FindAnalysisSpread(TeamSlot slot)
    {
        SetSpread closest = null;
        var closestScore = 0.0;
        foreach (var analysis in Data.Species[slot.Species].Analyses)
        {
            var shared = slot.Moves.Count(move => analysis.Moves.Exists(options => options.Contains(move)));
            var score = shared + (analysis.Items.Contains(slot.Item) ? ITEM_BONUS : 0)
                               + (analysis.Teras.Contains(slot.Tera) ? TERA_BONUS : 0);
            if (shared < Math.Min(SHARED_MOVES, slot.Moves.Count) || score <= closestScore)
            {
                continue;
            }

            var fitting = analysis.Natures
                .SelectMany(nature => analysis.EffortValues.Select(values => (Nature: nature, Values: values)))
                .FirstOrDefault(option => SetRules.FitsMoves(Data, option.Nature, option.Values, slot.Moves));
            if (fitting.Nature != null)
            {
                closest = new SetSpread(fitting.Nature, fitting.Values, analysis.IndividualValues, analysis.Abilities);
                closestScore = score;
            }
        }

        return closest;
    }

    private SetSpread DrawUsageSpread(TeamSlot slot, SpeciesData species)
    {
        var fitting = species.Spreads
            .Select(pair => (Spread: ParseSpread(pair.Key), Weight: pair.Value))
            .Where(option => SetRules.FitsMoves(Data, option.Spread.Nature, option.Spread.EffortValues, slot.Moves))
            .ToList();
        if (fitting.Count > 0)
        {
            return Draw(fitting);
        }

        return slot.Moves.Exists(move => Data.Moves[move].AttackStat == "spa") ? SPECIAL_SPREAD : PHYSICAL_SPREAD;
    }

    private string DrawAbility(SpeciesData species, IReadOnlyList<string> recommended)
    {
        var options = species.Abilities.Where(ability => recommended.Contains(ability.Key)).ToList();
        if (options.Count == 0)
        {
            options = species.Abilities.ToList();
        }

        return Draw(options.Select(ability => (ability.Key, ability.Value + ABILITY_FLOOR)).ToList());
    }

    private T Draw<T>(List<(T Value, double Weight)> options)
    {
        var remaining = _randomService.NextDouble() * options.Sum(option => option.Weight);
        foreach (var (value, weight) in options)
        {
            remaining -= weight;
            if (remaining < 0)
            {
                return value;
            }
        }

        return options[^1].Value;
    }

    private int[] GetIndividualValues(TeamSlot slot, SpeciesData species, SetSpread spread)
    {
        var usesAttack = slot.Moves.Exists(move => Data.Moves[move].AttackStat == "atk");
        return SetRules.STATS.Select((stat, i) =>
        {
            // No Attack IVs without a use for them: less damage from Foul Play and confusion
            var value = spread.IndividualValues?[i] ?? (stat == "atk" && !usesAttack ? 0 : PERFECT_VALUE);
            // Hyper Training makes any IV 31, but a lower one must be the event's
            return value == PERFECT_VALUE ? value : species.EventIndividualValues?[i] ?? value;
        }).ToArray();
    }

    /// <summary>
    /// "Timid:0/0/4/252/0/252", as Smogon's usage statistics write it.
    /// </summary>
    private static SetSpread ParseSpread(string spread)
    {
        var parts = spread.Split(':');
        var values = parts[1].Split('/').Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        return new SetSpread(parts[0], values, null, []);
    }

    private static Dictionary<string, int> ToStats(int[] values) =>
        SetRules.STATS.Zip(values).ToDictionary(pair => pair.First, pair => pair.Second);
}
