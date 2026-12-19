using System.Globalization;
using System.Text.Json;

namespace ElsaMina.Core.Services.BotActions;

/// <summary>
/// Reads the arguments the model filled in, tolerating what models get wrong (numbers written as strings).
/// </summary>
public static class BotActionArguments
{
    /// <summary>
    /// The trimmed string argument, empty when it is missing.
    /// </summary>
    public static string ReadString(this JsonElement arguments, string name)
    {
        return TryGetArgument(arguments, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()?.Trim() ?? string.Empty
            : string.Empty;
    }

    public static int? ReadInt(this JsonElement arguments, string name)
    {
        var number = ReadDouble(arguments, name);
        return number.HasValue ? (int)Math.Round(number.Value) : null;
    }

    public static double? ReadDouble(this JsonElement arguments, string name)
    {
        if (!TryGetArgument(arguments, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out var parsed) => parsed,
            _ => null
        };
    }

    private static bool TryGetArgument(JsonElement arguments, string name, out JsonElement value)
    {
        value = default;
        return arguments.ValueKind == JsonValueKind.Object
               && arguments.TryGetProperty(name, out value)
               && value.ValueKind != JsonValueKind.Null;
    }
}
