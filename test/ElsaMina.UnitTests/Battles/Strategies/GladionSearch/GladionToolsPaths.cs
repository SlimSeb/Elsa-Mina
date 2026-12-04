namespace ElsaMina.UnitTests.Battles.Strategies.GladionSearch;

/// <summary>
/// Where the search's tools are on this machine: tools/gladion/pokemon-showdown and the gladion-mcts binary built in
/// tools/gladion/mcts, in the repository the tests run from. Tests that need them skip when they are missing.
/// </summary>
public static class GladionToolsPaths
{
    /// <summary>
    /// The pokemon-showdown checkout tools/gladion trains with (else its old place, ~/Documents/minipoke).
    /// </summary>
    public static string Showdown { get; } = InGladionTools("pokemon-showdown") ??
                                             Path.Join(
                                                 Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                                                 "Documents", "minipoke", "pokemon-showdown");

    /// <summary>
    /// The gladion-mcts binary (cargo build --release in tools/gladion/mcts), or "" when the repository isn't found.
    /// </summary>
    public static string MctsEngine { get; } =
        InGladionTools(Path.Join("mcts", "target", "release", "gladion-mcts")) ?? "";

    private static string InGladionTools(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var candidate = Path.Join(directory.FullName, "tools", "gladion", relativePath);
            if (File.Exists(Path.Join(directory.FullName, "ElsaMina.slnx")) &&
                (Directory.Exists(candidate) || File.Exists(candidate)))
            {
                return candidate;
            }
        }

        return null;
    }
}
