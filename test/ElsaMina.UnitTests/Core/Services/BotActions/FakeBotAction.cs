using System.Text.Json;
using ElsaMina.Core.Contexts;
using ElsaMina.Core.Services.BotActions;
using ElsaMina.Core.Services.Rooms;

namespace ElsaMina.UnitTests.Core.Services.BotActions;

/// <summary>
/// An action of the "UnitTests" feature, which records the value it was called with.
/// </summary>
public class FakeBotAction : IBotAction
{
    public string Name { get; init; } = "fake_action";
    public string Description => "A fake action";
    public string ParametersJsonSchema => """{ "type": "object", "properties": { "value": { "type": "string" } } }""";
    public Rank RequiredRank { get; init; } = Rank.Regular;
    public bool RequiresConfirmation { get; init; }
    public bool IsWhitelistOnly { get; init; }
    public string Result { get; init; } = "done";
    public Exception ExceptionToThrow { get; init; }
    public List<string> ReceivedValues { get; } = [];

    public Task<string> ExecuteAsync(IContext context, JsonElement arguments,
        CancellationToken cancellationToken = default)
    {
        if (ExceptionToThrow != null)
        {
            throw ExceptionToThrow;
        }

        ReceivedValues.Add(arguments.ReadString("value"));
        return Task.FromResult(Result);
    }
}
