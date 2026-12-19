using System.Net;
using System.Text.Json;
using ElsaMina.Commands.Showdown;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.Http;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace ElsaMina.UnitTests.Commands.Showdown;

public class ShowAvatarActionTest
{
    private IHttpService _httpService;
    private IContext _context;
    private ShowAvatarAction _action;

    [SetUp]
    public void SetUp()
    {
        _httpService = Substitute.For<IHttpService>();
        _context = Substitute.For<IContext>();
        _action = new ShowAvatarAction(_httpService);
    }

    [Test]
    [TestCase("cynthia-gen4", "cynthia-gen4")]
    [TestCase("Red!", "red")]
    [TestCase("lucas\\n/declare hi", "lucasdeclarehi")]
    public async Task Test_ExecuteAsync_ShouldShowTheAvatar_WithOnlyWhatANameHolds(string avatar, string shownAvatar)
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Avatar(avatar));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo($"The avatar {shownAvatar} is shown in the chat."));
            _context.Received(1).Reply(
                $"!show https://play.pokemonshowdown.com/sprites/trainers/{shownAvatar}.png", rankAware: true);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldNotShowAnything_WhenTheAvatarDoesNotExist()
    {
        // Arrange
        _httpService.SendForStringAsync(Arg.Any<HttpRequest>(), Arg.Any<CancellationToken>())
            .Throws(new HttpException(HttpStatusCode.NotFound, "Not found"));

        // Act
        var result = await _action.ExecuteAsync(_context, Avatar("nobody"));

        // Assert
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo("There is no avatar named nobody."));
            _context.DidNotReceiveWithAnyArgs().Reply(default);
        }
    }

    [Test]
    public async Task Test_ExecuteAsync_ShouldRefuse_WhenTheAvatarIsACustomOne()
    {
        // Act
        var result = await _action.ExecuteAsync(_context, Avatar("#elsamina"));

        // Assert
        Assert.That(result, Is.EqualTo("#elsamina is a custom avatar: those cannot be shown."));
    }

    private static JsonElement Avatar(string avatar) => JsonElement.Parse($$"""{ "avatar": "{{avatar}}" }""");
}
