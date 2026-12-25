using System.Text.Json;

namespace ElsaMina.Commands.TeamBuilding;

/// <summary>
/// teambuilder_spec.json: a team as 48 tokens, 6 Pokémon x (species, item, ability, Tera type, 4 moves). Port of
/// tools/teambuilder/tokens.py.
/// </summary>
public sealed class TeamVocabulary
{
    public const int POKEMON_COUNT = 6;
    public const int SLOT_COUNT = 8;
    public const int MOVE_COUNT = 4;
    public const int FIRST_MOVE_SLOT = 4;
    public const int TOKEN_COUNT = POKEMON_COUNT * SLOT_COUNT;
    private const int SUPPORTED_VERSION = 1;

    private static readonly string[] FIELD_NAMES = ["species", "item", "ability", "tera", "move"];

    private readonly int[] _firstIds = new int[FIELD_NAMES.Length];
    private readonly long[] _otherIds = new long[FIELD_NAMES.Length];
    private readonly string[][] _values = new string[FIELD_NAMES.Length][];
    private readonly Dictionary<string, int>[] _ids = new Dictionary<string, int>[FIELD_NAMES.Length];
    private readonly List<string> _months;
    private readonly List<int> _ratingEdges;

    public TeamVocabulary(JsonElement spec)
    {
        var version = spec.GetProperty("spec_version").GetInt32();
        if (version != SUPPORTED_VERSION)
        {
            throw new InvalidDataException($"Team builder spec version {version}, expected {SUPPORTED_VERSION}");
        }

        var special = spec.GetProperty("special_tokens");
        UnknownToken = special.GetProperty("unknown").GetInt64();
        MaskToken = special.GetProperty("mask").GetInt64();
        Size = spec.GetProperty("vocab_size").GetInt32();
        for (var i = 0; i < FIELD_NAMES.Length; i++)
        {
            var field = spec.GetProperty("vocab").GetProperty(FIELD_NAMES[i]);
            _firstIds[i] = field.GetProperty("first_id").GetInt32();
            _otherIds[i] = special.GetProperty("other").GetProperty(FIELD_NAMES[i]).GetInt64();
            // The spec has the species' names, everything else in the bot goes by id
            _values[i] = ReadStrings(field.GetProperty("values")).Select(ToId).ToArray();
            _ids[i] = _values[i].Index().ToDictionary(pair => pair.Item, pair => _firstIds[i] + pair.Index);
        }

        _months = ReadStrings(spec.GetProperty("months").GetProperty("values")).ToList();
        _ratingEdges = spec.GetProperty("ratings").GetProperty("edges").EnumerateArray()
            .Select(edge => edge.GetInt32()).ToList();
    }

    public long UnknownToken { get; }
    public long MaskToken { get; }
    public int Size { get; }

    public int FirstId(TeamField field) => _firstIds[(int)field];

    public int Count(TeamField field) => _values[(int)field].Length;

    public string Value(TeamField field, int token) => _values[(int)field][token - FirstId(field)];

    public bool TryGetId(TeamField field, string value, out int token) =>
        _ids[(int)field].TryGetValue(value, out token);

    /// <summary>
    /// The value's token, "other" for one too rare for the vocabulary, "unknown" without a value.
    /// </summary>
    public long Token(TeamField field, string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return UnknownToken;
        }

        return TryGetId(field, value, out var token) ? token : _otherIds[(int)field];
    }

    /// <summary>
    /// A month (YYYY-MM) after the training data counts as its last one.
    /// </summary>
    public long MonthId(string month) =>
        1 + Math.Max(0, _months.Count(known => string.CompareOrdinal(known, month) <= 0) - 1);

    public long RatingId(int rating) => 1 + _ratingEdges.Count(edge => rating >= edge);

    /// <summary>
    /// A team as the networks read it. Abilities stay unknown: the ones battles reveal are misleading (Dragonite's Inner
    /// Focus is announced, its Multiscale never), so the models are used without them.
    /// </summary>
    public long[] Encode(IReadOnlyList<TeamSlot> team)
    {
        var tokens = new long[TOKEN_COUNT];
        Array.Fill(tokens, UnknownToken);
        for (var i = 0; i < team.Count; i++)
        {
            var offset = i * SLOT_COUNT;
            tokens[offset + (int)TeamField.Species] = Token(TeamField.Species, team[i].Species);
            tokens[offset + (int)TeamField.Item] = Token(TeamField.Item, team[i].Item);
            tokens[offset + (int)TeamField.Tera] = Token(TeamField.Tera, team[i].Tera);
            for (var j = 0; j < team[i].Moves.Count; j++)
            {
                tokens[offset + FIRST_MOVE_SLOT + j] = Token(TeamField.Move, team[i].Moves[j]);
            }
        }

        return tokens;
    }

    private static IEnumerable<string> ReadStrings(JsonElement array) =>
        array.EnumerateArray().Select(value => value.GetString());

    private static string ToId(string value) => ElsaMina.Core.Utils.StringExtensions.ToLowerAlphaNum(value);
}
