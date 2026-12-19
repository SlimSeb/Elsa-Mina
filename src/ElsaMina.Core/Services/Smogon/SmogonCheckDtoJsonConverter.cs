using System.Text.Json;
using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.Smogon;

/// <summary>
/// Smogon wrote each check as an array [n, p, d] up to the February 2026 statistics, and as an object
/// {"n", "p", "d"} since March 2026: both are read, since older months can still be asked for. Any other shape
/// is read as null rather than failing, so one odd check does not lose the whole month's statistics.
/// </summary>
public class SmogonCheckDtoJsonConverter : JsonConverter<SmogonCheckDto>
{
    private const int VALUE_COUNT = 3;
    private const string MATCHUP_COUNT_KEY = "n";
    private const string KO_OR_SWITCH_CHANCE_KEY = "p";
    private const string STANDARD_DEVIATION_KEY = "d";

    public override SmogonCheckDto Read(ref Utf8JsonReader reader, Type typeToConvert,
        JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.StartArray:
                return ReadArray(ref reader);
            case JsonTokenType.StartObject:
                return ReadObject(ref reader);
            default:
                reader.Skip();
                return null;
        }
    }

    public override void Write(Utf8JsonWriter writer, SmogonCheckDto value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteNumber(MATCHUP_COUNT_KEY, value.MatchupCount);
        writer.WriteNumber(KO_OR_SWITCH_CHANCE_KEY, value.KoOrSwitchChance);
        writer.WriteNumber(STANDARD_DEVIATION_KEY, value.StandardDeviation);
        writer.WriteEndObject();
    }

    private static SmogonCheckDto ReadArray(ref Utf8JsonReader reader)
    {
        var values = new List<double>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            if (reader.TokenType == JsonTokenType.Number)
            {
                values.Add(reader.GetDouble());
            }
            else
            {
                reader.Skip();
            }
        }

        return values.Count == VALUE_COUNT ? new SmogonCheckDto(values[0], values[1], values[2]) : null;
    }

    private static SmogonCheckDto ReadObject(ref Utf8JsonReader reader)
    {
        var values = new Dictionary<string, double>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var key = reader.GetString();
            reader.Read();
            if (key != null && reader.TokenType == JsonTokenType.Number)
            {
                values[key] = reader.GetDouble();
            }
            else
            {
                reader.Skip();
            }
        }

        return values.TryGetValue(MATCHUP_COUNT_KEY, out var matchupCount)
               && values.TryGetValue(KO_OR_SWITCH_CHANCE_KEY, out var koOrSwitchChance)
               && values.TryGetValue(STANDARD_DEVIATION_KEY, out var standardDeviation)
            ? new SmogonCheckDto(matchupCount, koOrSwitchChance, standardDeviation)
            : null;
    }
}
