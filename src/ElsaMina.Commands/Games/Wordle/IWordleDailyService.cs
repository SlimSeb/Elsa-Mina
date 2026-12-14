using System.Globalization;

namespace ElsaMina.Commands.Games.Wordle;

public interface IWordleDailyService
{
    /// <summary>
    /// The words a player may guess in the given culture (French when the culture is French, English otherwise):
    /// a full dictionary, every answer included.
    /// </summary>
    IReadOnlyList<string> GetWords(CultureInfo culture);

    /// <summary>
    /// The words the answer of the day is drawn from in the given culture: Pokémon names and terms.
    /// </summary>
    IReadOnlyList<string> GetAnswers(CultureInfo culture);

    /// <summary>
    /// The answer of the day, identical for every player of the same language in the same room and
    /// changing once per day, where the day boundary is computed in the given timezone.
    /// </summary>
    string GetDailyAnswer(CultureInfo culture, TimeZoneInfo timeZone);

    /// <summary>
    /// The current calendar day in the given timezone, used as the wordle "day".
    /// </summary>
    DateOnly GetToday(TimeZoneInfo timeZone);

    Task<bool> HasPlayedTodayAsync(string userId, TimeZoneInfo timeZone,
        CancellationToken cancellationToken = default);
}
