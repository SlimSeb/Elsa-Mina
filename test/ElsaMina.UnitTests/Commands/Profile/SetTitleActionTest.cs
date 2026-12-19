using System.Text.Json;
using ElsaMina.Commands.Profile;
using ElsaMina.Commands.Users.RoomUserData;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Rooms;
using NSubstitute;

namespace ElsaMina.UnitTests.Commands.Profile;

public class SetTitleActionTest
{
    private IRoomUserDataService _roomUserDataService;
    private IContext _context;
    private SetTitleAction _action;

    [SetUp]
    public void SetUp()
    {
        _roomUserDataService = Substitute.For<IRoomUserDataService>();
        _context = Substitute.For<IContext>();
        _context.RoomId.Returns("room");
        _action = new SetTitleAction(_roomUserDataService);
    }

    [Test]
    public void Test_Properties_ShouldNeedVoicedRankAndConfirmation()
    {
        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(_action.RequiredRank, Is.EqualTo(Rank.Voiced));
            Assert.That(_action.RequiresConfirmation, Is.True);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldSaveTheTitleAsText_WhenItContainsHtml()
    {
        // Act
        var result = await _action.ExecuteAsync(_context,
            Arguments("Some Player", "<b>Champion</b> \\u0007of 2026"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("The title of someplayer is now \"<b>Champion</b> of 2026\"."));
            await _roomUserDataService.Received(1).SetUserTitleAsync("room", "someplayer",
                "&lt;b&gt;Champion&lt;/b&gt; of 2026", Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRemoveTheTitle_WhenItIsEmpty()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("someplayer", " "));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("The title of someplayer was removed."));
            await _roomUserDataService.Received(1).SetUserTitleAsync("room", "someplayer", string.Empty,
                Arg.Any<CancellationToken>());
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotSaveTheTitle_WhenItIsTooLong()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Arguments("someplayer", new string('a', 451)));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("The title is too long: 450 characters at most."));
            await _roomUserDataService.DidNotReceiveWithAnyArgs().SetUserTitleAsync(default, default, default);
        }
    }

    private static JsonElement Arguments(string user, string title) =>
        JsonElement.Parse($$"""{ "user": "{{user}}", "title": "{{title}}" }""");
}
