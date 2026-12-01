using ElsaMina.Logging;

namespace ElsaMina.Core.Services.Config;

/// <summary>
/// Les paramètres dont le runtime du bot a besoin : connexion, identité, rooms et accès. Les autres projets ont
/// leurs propres interfaces (bdd, cloud, features), toutes implémentées par la config chargée depuis config.json
/// </summary>
public interface IConfiguration : ILoggingConfiguration
{
    string Host { get; }
    string Port { get; }
    string Name { get; }
    string Password { get; }
    string Trigger { get; }
    IEnumerable<string> Rooms { get; }
    IEnumerable<string> RoomBlacklist { get; }
    IEnumerable<string> Whitelist { get; }
    string Avatar { get; }
    string DefaultRoom { get; }
    string BugReportLink { get; }
    string GithubToken { get; }
    string GithubRepository { get; }
    string DefaultLocaleCode { get; }
    string MistralApiKey { get; }
    string ChatGptApiKey { get; }
    string GeminiApiKey { get; }
    TimeSpan LoginRetryDelay { get; }

    /// <summary>
    /// Connected to pkmn.bot, the bot arena, instead of a Showdown server: the password is the bot's token, sent with
    /// /trn where Showdown takes a login assertion, and the arena starts the bot's battles itself. It has no rooms, chat
    /// or challenges to answer, and closes every connection on its updates, so the bot reconnects sooner.
    /// </summary>
    bool IsArena { get; }
}
