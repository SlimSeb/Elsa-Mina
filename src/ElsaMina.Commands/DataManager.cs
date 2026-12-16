using ElsaMina.Commands.Games.GuessingGame.Capitals;
using ElsaMina.Commands.Games.GuessingGame.Countries;
using ElsaMina.Commands.Games.GuessingGame.PokeDesc;
using ElsaMina.Logging;
using System.Text.Json;

namespace ElsaMina.Commands;

public class DataManager : IDataManager
{
    // Next to the bot's assemblies, not in the working directory: the Docker image runs the bot from its data volume
    private static readonly string DefaultDataDirectory = Path.Join(AppContext.BaseDirectory, "Data");

    private readonly string _dataDirectory;
    private readonly Lazy<ICountriesGameData> _countriesGameData;
    private readonly Lazy<IReadOnlyList<PokemonDescription>> _pokemonDescriptions;
    private readonly Lazy<ICapitalCitiesGameData> _capitalCitiesGameData;
    private readonly Lazy<IReadOnlyList<string>> _wordleWords;
    private readonly Lazy<IReadOnlyList<string>> _wordleWordsFr;
    private readonly Lazy<IReadOnlyList<string>> _wordleAnswers;
    private readonly Lazy<IReadOnlyList<string>> _wordleAnswersFr;
    private readonly Lazy<IReadOnlyList<string>> _semantixWordsFr;
    private readonly Lazy<IReadOnlyList<string>> _semantixAnswersFr;

    public DataManager() : this(DefaultDataDirectory)
    {
    }

    public DataManager(string dataDirectory)
    {
        _dataDirectory = dataDirectory;

        _countriesGameData = new Lazy<ICountriesGameData>(LoadCountriesGameData);
        _pokemonDescriptions = new Lazy<IReadOnlyList<PokemonDescription>>(() =>
            LoadDataFromFile<List<PokemonDescription>>("pokedesc.json"));
        _capitalCitiesGameData = new Lazy<ICapitalCitiesGameData>(LoadCapitalCitiesGameData);
        _wordleWords = new Lazy<IReadOnlyList<string>>(() =>
            LoadDataFromFile<List<string>>("wordle_words.json"));
        _wordleWordsFr = new Lazy<IReadOnlyList<string>>(() =>
            LoadDataFromFile<List<string>>("wordle_words_fr.json"));
        _wordleAnswers = new Lazy<IReadOnlyList<string>>(() =>
            LoadDataFromFile<List<string>>("wordle_answers.json"));
        _wordleAnswersFr = new Lazy<IReadOnlyList<string>>(() =>
            LoadDataFromFile<List<string>>("wordle_answers_fr.json"));
        _semantixWordsFr = new Lazy<IReadOnlyList<string>>(() =>
            LoadDataFromFile<List<string>>("semantix_words_fr.json"));
        _semantixAnswersFr = new Lazy<IReadOnlyList<string>>(() =>
            LoadDataFromFile<List<string>>("semantix_answers_fr.json"));
    }

    public ICountriesGameData CountriesGameData => _countriesGameData.Value;
    public IReadOnlyList<PokemonDescription> PokemonDescriptions => _pokemonDescriptions.Value;
    public ICapitalCitiesGameData CapitalCitiesGameData => _capitalCitiesGameData.Value;
    public IReadOnlyList<string> WordleWords => _wordleWords.Value;
    public IReadOnlyList<string> WordleWordsFr => _wordleWordsFr.Value;
    public IReadOnlyList<string> WordleAnswers => _wordleAnswers.Value;
    public IReadOnlyList<string> WordleAnswersFr => _wordleAnswersFr.Value;
    public IReadOnlyList<string> SemantixWordsFr => _semantixWordsFr.Value;
    public IReadOnlyList<string> SemantixAnswersFr => _semantixAnswersFr.Value;

    private CountriesGameData LoadCountriesGameData()
    {
        return LoadDataFromFile<CountriesGameData>("countries_game.json") ?? new CountriesGameData { Countries = [] };
    }

    private CapitalCitiesGameData LoadCapitalCitiesGameData()
    {
        var capitalsList = LoadDataFromFile<List<CapitalCityData>>("capital_cities.json");
        return new CapitalCitiesGameData { Capitals = capitalsList ?? [] };
    }

    private static readonly JsonSerializerOptions DefaultJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private T LoadDataFromFile<T>(string fileName)
    {
        var filePath = Path.Join(_dataDirectory, fileName);
        try
        {
            using var stream = File.OpenRead(filePath);
            var data = JsonSerializer.Deserialize<T>(stream, DefaultJsonOptions);
            Log.Information("Loaded data from {0}", fileName);
            return data;
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Failed to load data from {0}", filePath);
            return default;
        }
    }
}
