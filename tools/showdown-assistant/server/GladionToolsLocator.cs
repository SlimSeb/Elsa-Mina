namespace ElsaMina.BattleAssistant;

/// <summary>
/// Finds the search's tools where tools/gladion keeps them, in the repository the server runs from: the
/// pokemon-showdown clone (tools/gladion/README.md) and the gladion-mcts binary built in tools/gladion/mcts.
/// </summary>
public static class GladionToolsLocator
{
    private const string SOLUTION_FILE = "ElsaMina.slnx";

    public static string ShowdownDirectory => Find("pokemon-showdown") ?? "";

    public static string MctsEngine => Find(Path.Join("mcts", "target", "release", "gladion-mcts")) ?? "";

    /// <summary>
    /// tools/gladion/<paramref name="relativePath"/> in the first parent of the server's directory holding the
    /// solution, null when it isn't there.
    /// </summary>
    private static string? Find(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (!File.Exists(Path.Join(directory.FullName, SOLUTION_FILE)))
            {
                continue;
            }

            var candidate = Path.Join(directory.FullName, "tools", "gladion", relativePath);
            return Directory.Exists(candidate) || File.Exists(candidate) ? candidate : null;
        }

        return null;
    }
}
