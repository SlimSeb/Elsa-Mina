using System.Globalization;
using System.Resources;
using ElsaMina.Commands.Games.Tarot;

namespace ElsaMina.UnitTests.Commands.Games.Tarot;

/// <summary>
/// Reads the shipped Games resources, culture by culture without falling back on another one, to check
/// the strings of the petit sec redeal and of the slam confirmation.
/// </summary>
[TestFixture]
public class TarotResourcesTest
{
    private static readonly string[] Locales = ["en-US", "fr-FR", "es-ES", "it-IT", "pt-BR", "de-DE"];

    private static readonly string[] SlamConfirmationKeys =
    [
        "tarot_slam_confirm_title",
        "tarot_slam_confirm_warning",
        "tarot_slam_confirm_button",
        "tarot_slam_cancel_button"
    ];

    private static readonly ResourceManager GamesResources =
        new("ElsaMina.Commands.Games.Resources.Games", typeof(TarotGame).Assembly);

    private static string GetString(string locale, string key) =>
        GamesResources.GetResourceSet(new CultureInfo(locale), createIfNotExists: true, tryParents: false)
            ?.GetString(key);

    [Test]
    public void Test_PetitSecRedeal_ShouldNameThePlayer_InEveryLocale([ValueSource(nameof(Locales))] string locale)
    {
        // A missing or empty string formats to nothing, so this also fails when the key is absent.
        var value = GetString(locale, "tarot_petit_sec_redeal") ?? string.Empty;

        Assert.That(string.Format(CultureInfo.InvariantCulture, value, "Alice"), Does.Contain("Alice"));
    }

    [Test]
    public void Test_SlamConfirmation_ShouldBeTranslated_InEveryLocale(
        [ValueSource(nameof(Locales))] string locale,
        [ValueSource(nameof(SlamConfirmationKeys))] string key)
    {
        var value = GetString(locale, key);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(value, Is.Not.Null.And.Not.Empty);
            Assert.That(value, Does.Not.Contain("{"), "the template passes no argument");
        }
    }

    /// <summary>
    /// The warning quotes what a slam is worth: it has to follow the scoring constants (in half-points).
    /// </summary>
    [Test]
    public void Test_SlamConfirmationWarning_ShouldQuoteTheScoredAmounts(
        [ValueSource(nameof(Locales))] string locale)
    {
        var value = GetString(locale, "tarot_slam_confirm_warning");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(value, Does.Contain((TarotConstants.SLAM_FAILED_HALF_POINTS / 2).ToString(CultureInfo.InvariantCulture)));
            Assert.That(value, Does.Contain((TarotConstants.SLAM_ANNOUNCED_HALF_POINTS / 2).ToString(CultureInfo.InvariantCulture)));
        }
    }
}
