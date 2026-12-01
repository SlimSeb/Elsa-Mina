using ElsaMina.Core.Services.Config;
using ElsaMina.Core.Services.Login;
using ElsaMina.Logging;

namespace ElsaMina.Core.Handlers.DefaultHandlers;

public class LoginHandler : Handler
{
    private readonly ILoginService _loginService;
    private readonly IClient _client;
    private readonly IConfiguration _configuration;

    public LoginHandler(ILoginService loginService, IClient client, IConfiguration configuration)
    {
        _loginService = loginService;
        _client = client;
        _configuration = configuration;
    }

    public override IReadOnlySet<string> HandledMessageTypes { get; } = new HashSet<string> { "challstr" };

    public override async Task HandleReceivedMessageAsync(string[] parts, string roomId = null, CancellationToken cancellationToken = default)
    {
        if (parts.Length <= 2 || parts[1] != "challstr")
        {
            return;
        }

        if (_configuration.IsArena)
        {
            // pkmn.bot takes the bot's token where Showdown takes the login server's assertion
            Log.Information("Logging in to the arena as {0}", _configuration.Name);
            await _client.SendAsync($"|/trn {_configuration.Name},0,{_configuration.Password}", cancellationToken);
            return;
        }

        var nonce = string.Join("|", parts[2..]);
        var response = await _loginService.Login(nonce, cancellationToken);
        Log.Information("Logged in as {0}", response.CurrentUser.Username);
        await _client.SendAsync($"|/trn {response.CurrentUser.Username},0,{response.Assertion}", cancellationToken);
    }
}
