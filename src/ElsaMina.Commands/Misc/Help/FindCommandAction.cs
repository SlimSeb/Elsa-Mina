using System.Globalization;
using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Resources;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Misc.Help;

public class FindCommandAction : IBotAction
{
    private const int MAX_RESULTS = 8;
    private const int MIN_KEYWORD_LENGTH = 3;
    // A keyword in a command's name or alias says more than one in its help
    private const int NAME_MATCH_BONUS = 2;
    private const string HELP_LANGUAGE = "en-US";

    private readonly ICommandExecutor _commandExecutor;
    private readonly IResourcesService _resourcesService;
    private readonly IConfiguration _configuration;

    public FindCommandAction(ICommandExecutor commandExecutor, IResourcesService resourcesService,
        IConfiguration configuration)
    {
        _commandExecutor = commandExecutor;
        _resourcesService = resourcesService;
        _configuration = configuration;
    }

    public string Name => "find_command";

    public string Description =>
        "Search the bot's commands by keywords, among those this user may run here, and get their syntax and help. " +
        "Use when someone asks how to do something with the bot or what a command does.";

    public string ParametersJsonSchema => """
        {
          "type": "object",
          "properties": {
            "query": { "type": "string", "description": "Keywords in English or in the user's language, e.g. add team, wordle leaderboard, profile color" }
          },
          "required": ["query"]
        }
        """;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        var query = arguments.ReadString("query");
        var keywords = query.ToLowerInvariant()
            .Split(query.Where(character => !char.IsLetterOrDigit(character)).Distinct().ToArray(),
                StringSplitOptions.RemoveEmptyEntries)
            .Where(keyword => keyword.Length >= MIN_KEYWORD_LENGTH || keyword.All(char.IsDigit))
            .Distinct()
            .ToList();
        if (keywords.Count == 0)
        {
            return Task.FromResult("Missing keywords.");
        }

        var trigger = _configuration.Trigger;
        var englishCulture = new CultureInfo(HELP_LANGUAGE);
        var matches = _commandExecutor.GetAllCommands()
            .Where(command => (!command.IsHidden || context.IsSenderWhitelisted)
                              && _commandExecutor.CanExecute(command.Name, context))
            .Select(command =>
            {
                var help = string.IsNullOrEmpty(command.HelpMessageKey)
                    ? string.Empty
                    : context.GetString(command.HelpMessageKey);
                return (Command: command, Help: help, Score: Score(command, help, englishCulture, keywords));
            })
            .Where(match => match.Score > 0)
            .OrderByDescending(match => match.Score)
            .ThenBy(match => match.Command.Name)
            .Take(MAX_RESULTS)
            .Select(match => Describe(match.Command, match.Help, trigger))
            .ToList();

        return Task.FromResult(matches.Count == 0
            ? $"No command matches \"{query}\". {trigger}allcommands lists them all."
            : string.Join("\n", matches));
    }

    private int Score(ICommand command, string help, CultureInfo englishCulture, List<string> keywords)
    {
        var names = string.Join(" ", command.Aliases.Prepend(command.Name)).ToLowerInvariant();
        var englishHelp = string.IsNullOrEmpty(command.HelpMessageKey)
            ? string.Empty
            : _resourcesService.GetString(command.HelpMessageKey, englishCulture);
        var text = $"{names} {command.Category} {help} {englishHelp}".ToLowerInvariant();
        return keywords.Sum(keyword =>
            (text.Contains(keyword) ? 1 : 0) + (names.Contains(keyword) ? NAME_MATCH_BONUS : 0));
    }

    private static string Describe(ICommand command, string help, string trigger)
    {
        var aliases = command.Aliases.ToList();
        var aliasesText = aliases.Count > 0 ? $" (aliases: {string.Join(", ", aliases)})" : string.Empty;
        var helpText = string.IsNullOrWhiteSpace(help) ? "no description" : help;
        return $"{trigger}{command.Name}{aliasesText}: {helpText}";
    }
}
