using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Clock;
using ElsaMina.Core.Services.Http;
using ElsaMina.Core.Services.Rooms;
using ElsaMina.Core.Services.Smogon;
using ElsaMina.Core.Utils;
using ElsaMina.Logging;

namespace ElsaMina.Commands.Showdown.SmogonStats;

public partial class UsageStatsAction : IBotAction
{
    private const Level PLAYER_LEVEL = Level.VeryHigh;
    private const int TOP_COUNT = 6;
    private const int MOST_USED_COUNT = 10;
    private const int CHECKS_COUNT = 5;
    // Smogon ranks checks by the chance to KO or force out minus 4 standard deviations
    private const int CHECK_DEVIATION_WEIGHT = 4;

    private readonly ISmogonUsageDataProvider _smogonUsageDataProvider;
    private readonly IClockService _clockService;

    public UsageStatsAction(ISmogonUsageDataProvider smogonUsageDataProvider, IClockService clockService)
    {
        _smogonUsageDataProvider = smogonUsageDataProvider;
        _clockService = clockService;
    }

    public string Name => "usage_stats";

    public string Description =>
        "Look up Smogon usage statistics in a format. With a Pokémon: its usage and rank, its most used moves, " +
        "items, abilities and teammates, and its best checks. Without one: the format's most used Pokémon. Use for " +
        "competitive questions (what does X run, how popular is it, what beats it, what is used the most). Random " +
        "battle formats have no usage statistics.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "pokemon": { "type": "string", "description": "English name as on Showdown, e.g. Great Tusk, Ogerpon-Wellspring. Leave out for the format's most used Pokémon" },
            "format": { "type": "string", "description": "Showdown format id, e.g. gen9ou, gen9vgc2025regh, gen4ou" },
            "month": { "type": "string", "description": "YYYY-MM, only when the user asks for a month: last month by default" }
          },
          "required": ["format"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public async Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var pokemon = arguments.ReadString("pokemon");
        var format = arguments.ReadString("format").ToLowerAlphaNum();
        if (format.Length == 0)
        {
            return "Missing the format.";
        }

        var month = arguments.ReadString("month");
        if (month.Length == 0)
        {
            var lastMonth = _clockService.CurrentUtcDateTime.AddMonths(-1);
            month = $"{lastMonth.Year:D4}-{lastMonth.Month:D2}";
        }
        else if (!MonthRegex().IsMatch(month))
        {
            return $"The month {month} is not written YYYY-MM.";
        }

        try
        {
            return pokemon.Length == 0
                ? await DescribeMostUsedAsync(format, month, cancellationToken)
                : await DescribePokemonAsync(pokemon, format, month, cancellationToken);
        }
        catch (HttpException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
            Log.Information("No usage statistics for {Format} in {Month}", format, month);
            return $"No usage statistics for {format} in {month}: the format id may be wrong, or the month not " +
                   "published yet (Smogon publishes a month early in the next one).";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Error(exception, "Could not read the usage statistics for {Format} in {Month}", format, month);
            return $"The usage statistics for {format} in {month} could not be read.";
        }
    }

    // The ranking file: a few dozen KB, where the full statistics weigh megabytes
    private async Task<string> DescribeMostUsedAsync(string format, string month,
        CancellationToken cancellationToken)
    {
        var ranking = await _smogonUsageDataProvider.GetUsageRankingAsync(month, format, PLAYER_LEVEL,
            cancellationToken);
        if (ranking.Count == 0)
        {
            return $"No usage statistics for {format} in {month}.";
        }

        var players = DescribePlayers(_smogonUsageDataProvider.GetRatingCutoff(format, PLAYER_LEVEL));
        var mostUsed = ranking
            .OrderBy(entry => entry.Rank)
            .Take(MOST_USED_COUNT)
            .Select(entry => $"#{entry.Rank} {entry.PokemonName} {entry.UsagePercentage:0.##}%");
        return $"Most used Pokémon in {format}, {month}, {players}, of {ranking.Count}: " +
               $"{string.Join(", ", mostUsed)}.";
    }

    private async Task<string> DescribePokemonAsync(string pokemon, string format, string month,
        CancellationToken cancellationToken)
    {
        var usageData = await _smogonUsageDataProvider.GetUsageDataAsync(month, format, PLAYER_LEVEL,
            cancellationToken);
        var pokemonId = pokemon.ToLowerAlphaNum();
        var entry = usageData?.Data?.FirstOrDefault(data => data.Key.ToLowerAlphaNum() == pokemonId);
        if (entry?.Key == null)
        {
            return $"{pokemon} has no usage in {format} in {month}.";
        }

        var (name, stats) = entry.Value;
        var rank = usageData.Data.Values.Count(data => data.Usage > stats.Usage) + 1;
        var totalWeight = stats.Abilities?.Values.Sum() ?? stats.Items?.Values.Sum() ?? 1.0;
        var players = DescribePlayers(usageData.Info?.Cutoff ?? 0);
        var lines = new List<string>
        {
            $"{name} in {format}, {month}, {players}: usage {stats.Usage * 100:0.##}%, " +
            $"#{rank} of {usageData.Data.Count}",
            $"Moves: {Top(stats.Moves, totalWeight)}",
            $"Items: {Top(stats.Items, totalWeight)}",
            $"Abilities: {Top(stats.Abilities, totalWeight)}",
            $"Teammates: {Top(stats.Teammates, totalWeight)}"
        };

        var checks = (stats.ChecksAndCounters ?? [])
            .Where(check => check.Value != null)
            .OrderByDescending(check =>
                check.Value.KoOrSwitchChance - CHECK_DEVIATION_WEIGHT * check.Value.StandardDeviation)
            .Take(CHECKS_COUNT)
            .Select(check => check.Key)
            .ToList();
        if (checks.Count > 0)
        {
            lines.Add($"Best checks: {string.Join(", ", checks)}");
        }

        return string.Join(". ", lines) + ".";
    }

    private static string DescribePlayers(double ratingCutoff)
    {
        return ratingCutoff > 0 ? $"players rated {ratingCutoff:0} or more" : "all players";
    }

    private static string Top(Dictionary<string, double> entries, double totalWeight)
    {
        if (entries == null || entries.Count == 0 || totalWeight <= 0)
        {
            return "none";
        }

        return string.Join(", ", entries
            .OrderByDescending(entry => entry.Value)
            .Take(TOP_COUNT)
            .Select(entry => $"{entry.Key} {entry.Value / totalWeight * 100:0.#}%"));
    }

    [GeneratedRegex(@"^\d{4}-\d{2}$")]
    private static partial Regex MonthRegex();
}
