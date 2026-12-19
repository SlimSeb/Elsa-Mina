using System.Text.Json;
using ElsaMina.Commands.Profile;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Commands;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Profile;

public class ShowProfileActionTest
{
    private ICommandInvoker _commandInvoker;
    private IContext _context;
    private ShowProfileAction _action;

    [SetUp]
    public void SetUp()
    {
        _commandInvoker = Substitute.For<ICommandInvoker>();
        _context = Substitute.For<IContext>();
        var sender = Substitute.For<IUser>();
        sender.UserId.Returns("sender");
        _context.Sender.Returns(sender);
        _action = new ShowProfileAction(_commandInvoker);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRunTheProfileCommand_WithTheUserIdOnly()
    {
        // Arrange
        _commandInvoker.TryInvokeAsync(_context, "profile", "someplayerlobby", Arg.Any<CancellationToken>()).Returns(true);

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "user": "Some Player, lobby" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("The profile of someplayerlobby is shown in the chat."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldShowTheSendersProfile_WhenNoUserIsGiven()
    {
        // Arrange
        _commandInvoker.TryInvokeAsync(_context, "profile", "sender", Arg.Any<CancellationToken>()).Returns(true);

        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("The profile of sender is shown in the chat."));
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaySo_WhenTheSenderMayNotRunTheCommand()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("""{ "user": "someplayer" }"""));

        // Assert
        Assert.That(result, Is.EqualTo("This user may not show profiles here."));
    }
}
