using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ElsaMina.Core.Utils;

public static partial class StringExtensions
{
    private static readonly Regex ALPHA_NUMERIC_FILTER_REGEX = AlphaNumericFilterRegex();

    private static readonly Regex WHITESPACE_BETWEEN_TAGS_REGEX = WhitespaceBetweenTagsRegex();

    private static readonly Regex EXCESS_WHITESPACE_BETWEEN_TAGS_REGEX = ExcessWhitespaceBetweenTagsRegex();

    private static readonly Regex HTML_TAG_REGEX = HtmlTagRegex();

    private static readonly Regex MULTIPLE_WHITESPACE_REGEX = MultipleWhitespaceRegex();

    private static readonly Regex IMAGE_LINK_REGEX = ImageLinkRegex();

    public static string ToLowerAlphaNum(this string text)
    {
        return ALPHA_NUMERIC_FILTER_REGEX.Replace(text.ToLower(), string.Empty);
    }

    public static string RemoveNewlines(this string text)
    {
        return text.Replace("\n", string.Empty);
    }

    /// <summary>
    /// Makes text written by someone else (a language model, a user) safe to send as the bot's chat message.
    /// Showdown runs each line of a message separately, and a line starting with / or ! as a command with the
    /// bot's rank: line breaks and control characters become spaces, and the characters that could start a
    /// command are removed from the start.
    /// </summary>
    public static string ToSafeChatMessage(this string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var lines = new string(text.Select(character => IsLineBreak(character) ? '\n' : character).ToArray())
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var message = string.Join(' ', lines);

        var start = 0;
        while (start < message.Length && CanStartCommand(message[start]))
        {
            start++;
        }

        return message[start..];
    }

    private static bool IsLineBreak(char character) =>
        char.IsControl(character)
        || char.GetUnicodeCategory(character) is UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;

    // Whitespace and invisible characters too, so that they cannot hide a / or ! from this check
    private static bool CanStartCommand(char character) =>
        character is '/' or '!'
        || char.IsWhiteSpace(character)
        || char.GetUnicodeCategory(character) == UnicodeCategory.Format;

    public static string RemoveWhitespacesBetweenTags(this string text)
    {
        return WHITESPACE_BETWEEN_TAGS_REGEX.Replace(text, "$1");
    }

    public static string CollapseWhitespacesBetweenTags(this string text)
    {
        return EXCESS_WHITESPACE_BETWEEN_TAGS_REGEX.Replace(text, " ");
    }

    public static string CollapseAttributeWhitespace(this string text)
    {
        return HTML_TAG_REGEX.Replace(text, match => MULTIPLE_WHITESPACE_REGEX.Replace(match.Value, " "));
    }

    public static string Capitalize(this string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        return text[0].ToString().ToUpper() + text[1..];
    }

    public static bool ToBoolean(this string text)
    {
        return text.Trim().ToLower() is "true" or "y" or "t" or "1" or "on";
    }

    public static string Shorten(this string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || maxLength <= 0)
        {
            return string.Empty;
        }

        var words = text.Split(' ');
        var output = new StringBuilder();
        var length = 0;

        foreach (var word in words)
        {
            if (length + word.Length > maxLength)
            {
                break;
            }

            if (output.Length > 0)
            {
                output.Append(' ');
                length++;
            }

            output.Append(word);
            length += word.Length;
        }

        if (length < text.Length)
        {
            output.Append("...");
        }

        return output.ToString();
    }

    /// <summary>
    /// Non-cryptographic MD5 digest, used only to reproduce Pokémon Showdown's username-colour
    /// algorithm and for the cosmetic ship command. Not used for security; do not use for secrets.
    /// </summary>
    public static string ToMd5Digest(this string text)
    {
        var stringBuilder = new StringBuilder();
#pragma warning disable S4790 // MD5 is required to match Showdown's name colours, nothing secret is hashed
        foreach (var octet in MD5.HashData(Encoding.UTF8.GetBytes(text)))
#pragma warning restore S4790
        {
            stringBuilder.Append(octet.ToString("x2").ToLower());
        }

        return stringBuilder.ToString();
    }

    public static bool IsValidImageLink(this string link) =>
        !string.IsNullOrWhiteSpace(link) && IMAGE_LINK_REGEX.IsMatch(link);

    /// <remarks>
    /// Credit : https://gist.github.com/Davidblkx/e12ab0bb2aff7fd8072632b396538560
    /// </remarks>
    public static int LevenshteinDistance(this string source, string other)
    {
        var source1Length = source.Length;
        var source2Length = other.Length;

        var matrix = new int[source1Length + 1, source2Length + 1];

        if (source1Length == 0)
        {
            return source2Length;
        }

        if (source2Length == 0)
        {
            return source1Length;
        }

        for (var i = 0; i <= source1Length; matrix[i, 0] = i++)
        {
            // Do nothing
        }

        for (var j = 0; j <= source2Length; matrix[0, j] = j++)
        {
            // Do nothing
        }

        for (var i = 1; i <= source1Length; i++)
        {
            for (var j = 1; j <= source2Length; j++)
            {
                var cost = other[j - 1] == source[i - 1] ? 0 : 1;

                matrix[i, j] = Math.Min(
                    Math.Min(matrix[i - 1, j] + 1, matrix[i, j - 1] + 1),
                    matrix[i - 1, j - 1] + cost);
            }
        }

        return matrix[source1Length, source2Length];
    }

    public static string RemoveExtension(this string fileName)
    {
        var extension = Path.GetExtension(fileName);
        return fileName[..^extension.Length];
    }
    
    public static bool IsSingleEmoji(this string input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return false;
        }

        var enumerator = StringInfo.GetTextElementEnumerator(input);
        
        // Must be exactly one text element (grapheme cluster)
        if (!enumerator.MoveNext())
        {
            return false;
        }

        var element = enumerator.GetTextElement();
        if (enumerator.MoveNext())
        {
            return false; // more than one grapheme
        }

        return IsEmojiTextElement(element);
    }

    public static bool IsAllEmoji(this string input)
    {
        if (string.IsNullOrEmpty(input))
            return false;

        var enumerator = StringInfo.GetTextElementEnumerator(input);
        while (enumerator.MoveNext())
        {
            if (!IsEmojiTextElement(enumerator.GetTextElement()))
                return false;
        }
        return true;
    }

    public static bool ContainsEmoji(this string input)
    {
        if (string.IsNullOrEmpty(input))
            return false;

        var enumerator = StringInfo.GetTextElementEnumerator(input);
        while (enumerator.MoveNext())
        {
            if (IsEmojiTextElement(enumerator.GetTextElement()))
                return true;
        }
        return false;
    }

    private static bool IsEmojiTextElement(string element)
    {
        if (string.IsNullOrEmpty(element)) return false;

        var codePoint = char.ConvertToUtf32(element, 0);

        // Regional indicator letters -> flag emoji (🇦-🇿)
        if (IsRegionalIndicator(codePoint) && element.Length >= 4)
        {
            return true;
        }

        // Keycap sequences: digit/# + U+FE0F + U+20E3
        if (IsKeycapBase(codePoint) && element.Contains('\u20E3'))
        {
            return true;
        }

        return IsEmojiCodePoint(codePoint);
    }

    // Unicode blocks that count as emoji, as (inclusive start, inclusive end) code point ranges:
    // Misc Symbols/Dingbats, Emoticons, Misc symbols & pictographs, Transport/map, Supplemental
    // symbols, Extended-A, Enclosed alphanumeric/ideographic supplements, Mahjong/domino tiles,
    // Misc technical, arrows, and the Tags block used in flag sequences.
    private static readonly (int Start, int End)[] EMOJI_CODE_POINT_RANGES =
    [
        (0x2600, 0x26FF), (0x2700, 0x27BF), (0x1F600, 0x1F64F), (0x1F300, 0x1F5FF),
        (0x1F680, 0x1F6FF), (0x1F900, 0x1F9FF), (0x1FA00, 0x1FA6F), (0x1FA70, 0x1FAFF),
        (0x1F100, 0x1F1FF), (0x1F200, 0x1F2FF), (0x1F000, 0x1F02F), (0x1F0A0, 0x1F0FF),
        (0x2300, 0x23FF), (0x2B00, 0x2BFF), (0x25A0, 0x25FF), (0x2100, 0x214F),
        (0xE0000, 0xE007F)
    ];

    private static bool IsEmojiCodePoint(int cp)
    {
        foreach (var (start, end) in EMOJI_CODE_POINT_RANGES)
        {
            if (cp >= start && cp <= end)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRegionalIndicator(int cp)
        => cp is >= 0x1F1E6 and <= 0x1F1FF;

    private static bool IsKeycapBase(int cp)
        => cp is (>= '0' and <= '9') or '#' or '*';

    [GeneratedRegex("[^A-Za-z0-9]", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex AlphaNumericFilterRegex();

    [GeneratedRegex(@"\s*(<[^>]+>)\s*", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex WhitespaceBetweenTagsRegex();

    [GeneratedRegex(@"\s{2,}(?=<)|(?<=>)\s{2,}", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex ExcessWhitespaceBetweenTagsRegex();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"\s{2,}", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex MultipleWhitespaceRegex();

    [GeneratedRegex("(http)?s?:(//[^\"']*.(?:png|jpg|jpeg|gif|png|svg))", RegexOptions.None, Constants.REGEX_MATCH_TIMEOUT_MILLISECONDS)]
    private static partial Regex ImageLinkRegex();
}
