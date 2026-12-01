using ElsaMina.Core;
using ElsaMina.Core.Handlers.DefaultHandlers;
using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Login;
using NSubstitute;

namespace ElsaMina.UnitTests.Core.Handlers.DefaultHandlers;

public class LoginHandlerTest
{
    private ILoginService _loginService;
    private IClient _client;
    private IConfiguration _configuration;
    private LoginHandler _handler;

    [SetUp]
    public void SetUp()
    {
        _loginService = Substitute.For<ILoginService>();
        _client = Substitute.For<IClient>();
        _configuration = Substitute.For<IConfiguration>();
        _handler = new LoginHandler(_loginService, _client, _configuration);
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldIgnore_WhenMessageIsNotChallstr()
    {
        // Arrange
        string[] message = ["", "othermessage", "data"];

        // Act
        await _handler.HandleReceivedMessageAsync(message);

        // Assert
        await _loginService.DidNotReceive().Login(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _client.DidNotReceive().SendAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldSendTrn_WhenLoginSucceeds()
    {
        // Arrange
        string[] message = ["", "challstr", "4", "nonce"];
        _loginService.Login("4|nonce", Arg.Any<CancellationToken>()).Returns(new LoginResponseDto
        {
            Assertion = "assertion",
            CurrentUser = new CurrentUserDto
            {
                IsLoggedIn = true,
                UserId = "lebot",
                Username = "LeBot"
            }
        });

        // Act
        await _handler.HandleReceivedMessageAsync(message);

        // Assert
        await _client.Received(1).SendAsync("|/trn LeBot,0,assertion", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task Test_HandleReceivedMessageAsync_ShouldSendTokenWithTrn_WhenOnTheArena()
    {
        // Arrange
        string[] message = ["", "challstr", "4", "nonce"];
        _configuration.IsArena.Returns(true);
        _configuration.Name.Returns("Gladion v1.1");
        _configuration.Password.Returns("pka_token");

        // Act
        await _handler.HandleReceivedMessageAsync(message);

        // Assert
        await _loginService.DidNotReceive().Login(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _client.Received(1).SendAsync("|/trn Gladion v1.1,0,pka_token", Arg.Any<CancellationToken>());
    }
}
