namespace ElsaMina.Battles.Strategies;

public static class BattleDecisionStrategyExtensions
{
    private const string SEARCH_SUFFIX = "_Search";
    private const string SEARCH_NAME_SUFFIX = "+search";
    private const string DEEP_SEARCH_SUFFIX = "_DeepSearch";
    private const string DEEP_SEARCH_NAME_SUFFIX = "+deep";

    /// <summary>
    /// The name staff type to pick the strategy: "damagecalc", "gladionv1-22m" for GladionV1_22M (the last underscore
    /// comes before the size, the others split a minor version: GladionV1_1_22M would be "gladionv1.1-22m"),
    /// "gladionv1-22m+search" for the search variant GladionV1_22M_Search and "gladionv1-22m+deep" for the deep search
    /// variant GladionV1_22M_DeepSearch.
    /// </summary>
    public static string GetName(this BattleDecisionStrategy strategy)
    {
        var model = strategy.ToString();
        var suffix = "";
        if (strategy.IsDeepSearch())
        {
            model = model[..^DEEP_SEARCH_SUFFIX.Length];
            suffix = DEEP_SEARCH_NAME_SUFFIX;
        }
        else if (strategy.IsOneTurnSearch())
        {
            model = model[..^SEARCH_SUFFIX.Length];
            suffix = SEARCH_NAME_SUFFIX;
        }

        var name = model.ToLowerInvariant();
        var sizeSeparator = name.LastIndexOf('_');
        if (sizeSeparator >= 0)
        {
            name = $"{name[..sizeSeparator].Replace('_', '.')}-{name[(sizeSeparator + 1)..]}";
        }

        return name + suffix;
    }

    /// <summary>
    /// A model's search variants (GladionV1_22M_Search, GladionV1_22M_DeepSearch): the same model, searching.
    /// </summary>
    public static bool IsSearch(this BattleDecisionStrategy strategy) =>
        strategy.IsOneTurnSearch() || strategy.IsDeepSearch();

    /// <summary>
    /// A model's deep search variant (GladionV1_22M_DeepSearch): its search, with poke-engine's MCTS on top.
    /// </summary>
    public static bool IsDeepSearch(this BattleDecisionStrategy strategy) =>
        strategy.ToString().EndsWith(DEEP_SEARCH_SUFFIX, StringComparison.Ordinal);

    /// <summary>
    /// The search variant of a model's strategy, or null when it has none.
    /// </summary>
    public static BattleDecisionStrategy? WithSearch(this BattleDecisionStrategy strategy) =>
        strategy.Variant(SEARCH_SUFFIX);

    /// <summary>
    /// The deep search variant of a model's strategy, or null when it has none.
    /// </summary>
    public static BattleDecisionStrategy? WithDeepSearch(this BattleDecisionStrategy strategy) =>
        strategy.Variant(DEEP_SEARCH_SUFFIX);

    private static bool IsOneTurnSearch(this BattleDecisionStrategy strategy) =>
        strategy.ToString().EndsWith(SEARCH_SUFFIX, StringComparison.Ordinal);

    private static BattleDecisionStrategy? Variant(this BattleDecisionStrategy strategy, string suffix) =>
        !strategy.IsSearch() && Enum.TryParse<BattleDecisionStrategy>(strategy + suffix, out var variant)
            ? variant
            : null;
}
