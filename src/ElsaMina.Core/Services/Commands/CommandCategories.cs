namespace ElsaMina.Core.Services.Commands;

/// <summary>
/// The feature a type belongs to, which the feature switches turn on and off: the folder under ElsaMina.Commands
/// ("Games" for ElsaMina.Commands.Games.Wordle), or the project ("Battles"). Core's own types have none.
/// </summary>
public static class CommandCategories
{
    private const string ROOT_NAMESPACE = "ElsaMina";
    private const string COMMANDS_PROJECT = "Commands";
    private const string CORE_PROJECT = "Core";

    public static string FromNamespace(string namespaceName)
    {
        var segments = namespaceName?.Split('.') ?? [];
        if (segments.Length < 2 || segments[0] != ROOT_NAMESPACE)
        {
            return string.Empty;
        }

        if (segments[1] == COMMANDS_PROJECT)
        {
            return segments.Length > 2 ? segments[2] : string.Empty;
        }

        return segments[1] == CORE_PROJECT ? string.Empty : segments[1];
    }
}
