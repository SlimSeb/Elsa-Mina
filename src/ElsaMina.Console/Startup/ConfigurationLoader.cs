using System.Text.Json;
using System.Text.Json.Serialization;
using ElsaMina.Core.Services.Config;

namespace ElsaMina.Console.Startup;

public static class ConfigurationLoader
{
    private const string CONFIG_FILE_NAME = "config.json";

    /// <summary>
    /// Another config file than config.json, such as arena.config.json to run the bot on pkmn.bot next to the one
    /// on Showdown.
    /// </summary>
    public const string CONFIG_FILE_VARIABLE = "ELSAMINA_CONFIG";

    public const string ARENA_BOT_NAME_VARIABLE = "ARENA_BOT_NAME";
    public const string ARENA_BOT_TOKEN_VARIABLE = "ARENA_BOT_TOKEN";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Converters =
        {
            new JsonStringEnumConverter(),
            new NumberOrStringToStringConverter()
        }
    };

    public static async Task<Configuration> LoadAsync()
    {
        var configFile = Environment.GetEnvironmentVariable(CONFIG_FILE_VARIABLE);
        using var streamReader = new StreamReader(string.IsNullOrWhiteSpace(configFile) ? CONFIG_FILE_NAME : configFile);
        var json = await streamReader.ReadToEndAsync();
        var configuration = JsonSerializer.Deserialize<Configuration>(json, Options);
        if (configuration.IsArena)
        {
            configuration.UseArena(Environment.GetEnvironmentVariable(ARENA_BOT_NAME_VARIABLE),
                Environment.GetEnvironmentVariable(ARENA_BOT_TOKEN_VARIABLE));
        }

        return configuration;
    }
}
