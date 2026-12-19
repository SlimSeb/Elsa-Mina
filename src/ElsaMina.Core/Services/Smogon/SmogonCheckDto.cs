using System.Text.Json.Serialization;

namespace ElsaMina.Core.Services.Smogon;

/// <summary>
/// How well a Pokémon checks another, from Smogon's "Checks and Counters": the number of matchups counted (n),
/// the chance it KOs or forces out the other (p) and that chance's standard deviation (d).
/// </summary>
[JsonConverter(typeof(SmogonCheckDtoJsonConverter))]
public record SmogonCheckDto(double MatchupCount, double KoOrSwitchChance, double StandardDeviation);
