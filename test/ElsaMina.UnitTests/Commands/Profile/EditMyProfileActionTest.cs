using System.Text.Json;
using ElsaMina.Commands.Profile;
using ElsaMina.Commands.Profile.EditProfilePanel;
using ElsaMina.Commands.Users.RoomUserData;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Profile;

public class EditMyProfileActionTest
{
    private IRoomUserDataService _roomUserDataService;
    private IContext _context;
    private EditMyProfileAction _action;

    [SetUp]
    public void SetUp()
    {
        _roomUserDataService = Substitute.For<IRoomUserDataService>();
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns("room");
        var sender = Substitute.For<IUser>();
        sender.UserId.Returns("ash");
        _context.Sender.Returns(sender);
        _action = new EditMyProfileAction(_roomUserDataService);
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldChangeTheSenderColorsAndEmoji()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "background_color": "Teal", "text_color": "white", "emoji": "🔥" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Profile updated: background_color teal, text_color white, emoji 🔥."));
            await _roomUserDataService.Received(1).SetUserBackgroundColorAsync("room", "ash",
                EditProfilePanelCommand.PROFILE_COLORS["teal"], Arg.Any<CancellationToken>());
            await _roomUserDataService.Received(1).SetUserTextColorAsync("room", "ash",
                EditProfilePanelCommand.PROFILE_TEXT_COLORS["white"], Arg.Any<CancellationToken>());
            await _roomUserDataService.Received(1).SetUserEmojiAsync("room", "ash", "🔥",
                Arg.Any<CancellationToken>());
            await _roomUserDataService.DidNotReceiveWithAnyArgs().SetUserLabelColorAsync(default, default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRemoveASetting_WhenAskedForNone()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "label_color": "none", "emoji": "none" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("Profile updated: label_color removed, emoji removed."));
            await _roomUserDataService.Received(1).SetUserLabelColorAsync("room", "ash", string.Empty,
                Arg.Any<CancellationToken>());
            await _roomUserDataService.Received(1).SetUserEmojiAsync("room", "ash", string.Empty,
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldReportTheSettingsItCouldNotChange()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse(
            """{ "background_color": "magenta", "emoji": "fire" }"""));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Does.StartWith("Profile unchanged. Not done: magenta is not a background_color"));
            Assert.That(result, Does.Contain("fire is not a single emoji"));
            await _roomUserDataService.DidNotReceiveWithAnyArgs().SetUserBackgroundColorAsync(default, default, default);
            await _roomUserDataService.DidNotReceiveWithAnyArgs().SetUserEmojiAsync(default, default, default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldAskForASetting_WhenNoneIsGiven()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, JsonElement.Parse("{}"));

        // Assert
        Assert.That(result, Is.EqualTo("Nothing to change: give at least one setting."));
    }
}
