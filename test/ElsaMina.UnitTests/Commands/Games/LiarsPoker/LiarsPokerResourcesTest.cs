using System.Collections;
using System.Globalization;
using System.Resources;
using ElsaMina.Commands.Games.LiarsPoker;

namespace ElsaMina.UnitTests.Commands.Games.LiarsPoker;

/// <summary>
/// Reads the shipped Games resources, culture by culture without falling back on another one.
/// </summary>
[TestFixture]
public class LiarsPokerResourcesTest
{
    private const string REFERENCE_LOCALE = "en-US";

    private static readonly string[] Locales = ["en-US", "fr-FR", "es-ES", "it-IT", "pt-BR", "de-DE"];

    private static readonly ResourceManager GamesResources =
        new("ElsaMina.Commands.Games.Resources.Games", typeof(LiarsPokerGame).Assembly);

    private static Dictionary<string, string> GetStrings(string locale) =>
        GamesResources.GetResourceSet(new CultureInfo(locale), createIfNotExists: true, tryParents: false)
            .Cast<DictionaryEntry>()
            .Where(entry => entry.Key.ToString().Contains("liarspoker", StringComparison.Ordinal))
            .ToDictionary(entry => entry.Key.ToString(), entry => entry.Value.ToString());

    private static List<string> GetPlaceholders(string value) =>
        Enumerable.Range(0, 5).Select(index => $"{{{index}}}").Where(value.Contains).ToList();

    [Test]
    public void Test_Strings_ShouldTakeTheSameArguments_InEveryLocale([ValueSource(nameof(Locales))] string locale)
    {
        var reference = GetStrings(REFERENCE_LOCALE);
        var strings = GetStrings(locale);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(strings.Keys, Is.EquivalentTo(reference.Keys));
            foreach (var (key, value) in strings)
            {
                Assert.That(GetPlaceholders(value), Is.EqualTo(GetPlaceholders(reference[key])), key);
            }
        }
    }

    [Test]
    public void Test_Hands_ShouldAllBeNamed_InEveryLocale([ValueSource(nameof(Locales))] string locale)
    {
        var strings = GetStrings(locale);

        var names = LiarsPokerHand.Above(null).Append(LiarsPokerHand.Nothing)
            .Select(hand => hand.Describe((key, arguments) =>
                string.Format(CultureInfo.InvariantCulture, strings[key], arguments)))
            .ToList();

        Assert.That(names, Is.Unique);
    }
}
