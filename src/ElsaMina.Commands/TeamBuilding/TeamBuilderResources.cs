using System.Text.Json;
using ElsaMina.Commands.TeamBuilding.Data;

namespace ElsaMina.Commands.TeamBuilding;

public sealed class TeamBuilderResources : ITeamBuilderResources
{
    private const int SUPPORTED_DATA_VERSION = 1;

    private readonly Lazy<TeamVocabulary> _vocabulary;
    private readonly Lazy<TeamBuilderData> _data;

    public TeamBuilderResources(TeamBuilderOptions options)
    {
        _vocabulary = new Lazy<TeamVocabulary>(() =>
        {
            using var document = JsonDocument.Parse(File.ReadAllBytes(options.SpecPath));
            return new TeamVocabulary(document.RootElement);
        });
        _data = new Lazy<TeamBuilderData>(() =>
        {
            var data = JsonSerializer.Deserialize<TeamBuilderData>(File.ReadAllBytes(options.DataPath));
            return data.DataVersion == SUPPORTED_DATA_VERSION
                ? data
                : throw new InvalidDataException(
                    $"Team builder data version {data.DataVersion}, expected {SUPPORTED_DATA_VERSION}");
        });
    }

    public TeamVocabulary Vocabulary => _vocabulary.Value;
    public TeamBuilderData Data => _data.Value;
}
