using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.Commands.Ai.Calc;

public class DamageCalcAction : IBotAction
{
    private const string TYPE = "type";
    private const string OBJECT = "object";
    private const string INTEGER = "integer";
    private const string STRING = "string";
    private const string BOOLEAN = "boolean";
    private const string PROPERTIES = "properties";
    private const string DESCRIPTION = "description";
    private const string REQUIRED = "required";

    private static readonly JsonSerializerOptions JSON_OPTIONS = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private static readonly string PARAMETERS_SCHEMA = BuildParametersSchema();

    private readonly IDamageCalculator _damageCalculator;

    public DamageCalcAction(IDamageCalculator damageCalculator)
    {
        _damageCalculator = damageCalculator;
    }

    public string Name => "damage_calc";

    public string Description =>
        "Calculate the damage a move does from one Pokémon to another with Showdown's damage calculator. Fill only " +
        "what the user says or clearly implies (252+ means 252 EVs with a boosting nature, e.g. Adamant or Modest), " +
        "the calculator picks defaults for the rest. Use English names exactly as on Showdown.";

    public string ParametersJsonSchema => PARAMETERS_SCHEMA;

    public Rank RequiredRank => Rank.Regular;
    public bool RequiresConfirmation => false;

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        CalcRequestDto request;
        try
        {
            request = arguments.Deserialize<CalcRequestDto>(JSON_OPTIONS);
        }
        catch (JsonException exception)
        {
            return Task.FromResult($"The arguments do not match the schema: {exception.Message}");
        }

        if (string.IsNullOrWhiteSpace(request?.Attacker?.Name) || string.IsNullOrWhiteSpace(request.Defender?.Name)
                                                               || string.IsNullOrWhiteSpace(request.Move))
        {
            return Task.FromResult("Missing the attacker, the defender or the move.");
        }

        try
        {
            return Task.FromResult(_damageCalculator.Calculate(request));
        }
        catch (Exception exception)
        {
            return Task.FromResult($"The calculation failed ({exception.Message}): check that every name is " +
                                   "written exactly as on Showdown.");
        }
    }

    private static string BuildParametersSchema()
    {
        var schema = new JsonObject
        {
            [TYPE] = OBJECT,
            [PROPERTIES] = new JsonObject
            {
                ["gen"] = Property(INTEGER, "Generation, 9 by default"),
                ["attacker"] = PokemonSchema("The Pokémon using the move"),
                ["defender"] = PokemonSchema("The Pokémon taking the hit"),
                ["move"] = Property(STRING, "The move, e.g. Earthquake"),
                ["isCrit"] = Property(BOOLEAN, "A critical hit"),
                ["hits"] = Property(INTEGER, "Hits of a multi-hit move"),
                ["field"] = new JsonObject
                {
                    [TYPE] = OBJECT,
                    [PROPERTIES] = new JsonObject
                    {
                        ["gameType"] = Enumeration("Singles by default", "Singles", "Doubles"),
                        ["weather"] = Enumeration("Weather", "Sun", "Rain", "Sand", "Snow", "Hail"),
                        ["terrain"] = Enumeration("Terrain", "Electric", "Grassy", "Psychic", "Misty"),
                        ["attackerSide"] = SideSchema("The attacker's side"),
                        ["defenderSide"] = SideSchema("The defender's side")
                    }
                }
            },
            [REQUIRED] = new JsonArray("attacker", "defender", "move")
        };
        return schema.ToJsonString();
    }

    private static JsonObject PokemonSchema(string description)
    {
        return new JsonObject
        {
            [TYPE] = OBJECT,
            [DESCRIPTION] = description,
            [PROPERTIES] = new JsonObject
            {
                ["name"] = Property(STRING, "e.g. Garchomp, Urshifu-Rapid-Strike"),
                ["level"] = Property(INTEGER, "100 by default"),
                ["nature"] = Property(STRING, "e.g. Adamant"),
                ["ability"] = Property(STRING, "e.g. Rough Skin"),
                ["item"] = Property(STRING, "e.g. Life Orb"),
                ["status"] = Enumeration("Status condition", "brn", "psn", "tox", "par", "slp", "frz"),
                ["teraType"] = Property(STRING, "Tera type when terastallized, e.g. Fairy"),
                ["evs"] = StatsSchema("EVs, 0 to 252 each"),
                ["ivs"] = StatsSchema("IVs, 0 to 31 each, 31 by default"),
                ["boosts"] = StatsSchema("Stat stages, -6 to 6, e.g. +2 Atk is atk 2")
            },
            [REQUIRED] = new JsonArray("name")
        };
    }

    private static JsonObject StatsSchema(string description)
    {
        var properties = new JsonObject();
        foreach (var stat in new[] { "hp", "atk", "def", "spa", "spd", "spe" })
        {
            properties[stat] = new JsonObject { [TYPE] = INTEGER };
        }

        return new JsonObject { [TYPE] = OBJECT, [DESCRIPTION] = description, [PROPERTIES] = properties };
    }

    private static JsonObject SideSchema(string description)
    {
        return new JsonObject
        {
            [TYPE] = OBJECT,
            [DESCRIPTION] = description,
            [PROPERTIES] = new JsonObject
            {
                ["isReflect"] = new JsonObject { [TYPE] = BOOLEAN },
                ["isLightScreen"] = new JsonObject { [TYPE] = BOOLEAN },
                ["isAuroraVeil"] = new JsonObject { [TYPE] = BOOLEAN },
                ["isStealthRock"] = new JsonObject { [TYPE] = BOOLEAN },
                ["spikes"] = Property(INTEGER, "Layers of Spikes, 0 to 3"),
                ["isHelpingHand"] = new JsonObject { [TYPE] = BOOLEAN },
                ["isTailwind"] = new JsonObject { [TYPE] = BOOLEAN },
                ["isFriendGuard"] = new JsonObject { [TYPE] = BOOLEAN }
            }
        };
    }

    private static JsonObject Property(string type, string description)
    {
        return new JsonObject { [TYPE] = type, [DESCRIPTION] = description };
    }

    private static JsonObject Enumeration(string description, params string[] values)
    {
        return new JsonObject
        {
            [TYPE] = STRING,
            [DESCRIPTION] = description,
            ["enum"] = new JsonArray(values.Select(value => (JsonNode)value).ToArray())
        };
    }
}
