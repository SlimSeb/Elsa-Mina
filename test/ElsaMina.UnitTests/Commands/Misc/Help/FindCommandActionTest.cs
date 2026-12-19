using System.Globalization;
using System.Text.Json;
using ElsaMina.Commands.Misc.Help;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Resources;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Misc.Help;

public class FindCommandActionTest
{
    private ICommandExecutor _commandExecutor;
    private IResourcesService _resourcesService;
    private IConfiguration _configuration;
    private IContext _context;
    private FindCommandAction _action;

    [SetUp]
    public void SetUp()
    {
        _commandExecutor = Substitute.For<ICommandExecutor>();
        _resourcesService = Substitute.For<IResourcesService>();
        _configuration = Substitute.For<IConfiguration>();
        _configuration.Trigger.Returns("-");
        _context = Substitute.For<IContext>();
        _commandExecutor.CanExecute(Arg.Any<string>(), _context).Returns(true);
        _action = new FindCommandAction(_commandExecutor, _resourcesService, _configuration);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldListTheMatchingCommands_BestFirst()
    {
        // Arrange
        SetCommands(
            Command("profile", "Shows a profile", "profile_help"),
            Command("add-team", "Adds a team to the room. Syntax: -add-team <link>", "add_team_help", "addteam"),
            Command("team-list", "Lists the room's teams", "team_list_help"));

        // Act
        var result = await _action.ExecuteAsync(_context, Query("add team"));

        // Assert
        var lines = result.Split('\n');
        using (Assert.EnterMultipleScope())
        {
            Assert.That(lines, Has.Length.EqualTo(2));
            Assert.That(lines[0], Is.EqualTo("-add-team (aliases: addteam): Adds a team to the room. Syntax: -add-team <link>"));
            Assert.That(lines[1], Does.StartWith("-team-list"));
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldMatchTheEnglishHelp_WhenTheRoomSpeaksAnotherLanguage()
    {
        // Arrange
        SetCommands(Command("add-team", "Ajoute une équipe", "add_team_help"));
        _resourcesService.GetString("add_team_help", Arg.Is<CultureInfo>(culture => culture.Name == "en-US"))
            .Returns("Adds a sample team");

        // Act
        var result = await _action.ExecuteAsync(_context, Query("sample"));

        // Assert
        Assert.That(result, Is.EqualTo("-add-team: Ajoute une équipe"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldLeaveOutTheCommandsTheUserMayNotRun()
    {
        // Arrange
        SetCommands(Command("deleteallteams", "Deletes every team", "delete_teams_help"));
        _commandExecutor.CanExecute("deleteallteams", _context).Returns(false);

        // Act
        var result = await _action.ExecuteAsync(_context, Query("delete teams"));

        // Assert
        Assert.That(result, Is.EqualTo("No command matches \"delete teams\". -allcommands lists them all."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldLeaveOutHiddenCommands_WhenTheUserIsNotWhitelisted()
    {
        // Arrange
        var hidden = Command("secretteams", "Secret teams", "secret_help");
        hidden.IsHidden.Returns(true);
        SetCommands(hidden);

        // Act
        var result = await _action.ExecuteAsync(_context, Query("teams"));

        // Assert
        Assert.That(result, Does.StartWith("No command matches"));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldAskForKeywords_WhenTheQueryHasNone()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Query("a ?"));

        // Assert
        Assert.That(result, Is.EqualTo("Missing keywords."));
    }

    private void SetCommands(params ICommand[] commands)
    {
        _commandExecutor.GetAllCommands().Returns(commands);
    }

    private ICommand Command(string name, string help, string helpKey, params string[] aliases)
    {
        var command = Substitute.For<ICommand>();
        command.Name.Returns(name);
        command.Aliases.Returns(aliases);
        command.Category.Returns("Misc");
        command.HelpMessageKey.Returns(helpKey);
        _context.GetString(helpKey).Returns(help);
        return command;
    }

    private static JsonElement Query(string query)
    {
        return JsonElement.Parse($$"""{ "query": "{{query}}" }""");
    }
}
