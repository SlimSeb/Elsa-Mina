using System.Text.Json;
using System.Text.Json.Serialization;
using ElsaMina.BattleAssistant;
using ElsaMina.Battles;
using ElsaMina.Battles.Strategies;
using ElsaMina.Battles.Strategies.Gladion;
using ElsaMina.Battles.Strategies.GladionSearch;
using ElsaMina.Battles.Strategies.GladionObservationV2;
using ElsaMina.Battles.Tracking;
using ElsaMina.Logging;

// The local server behind the Firefox extension: it follows the player's battles with the bot's own tracker, scores
// each decision with a Gladion model, and runs the other strategies (the searches, the other models) when the panel
// shows their tab (see ../README.md)
const string extensionOriginPrefix = "moz-extension://";

var builder = WebApplication.CreateBuilder(args);
// This machine's settings (paths to the simulator or the engine), ignored by git; the command line still wins
builder.Configuration.AddJsonFile("appsettings.Local.json", optional: true).AddCommandLine(args);
var options = builder.Configuration.Get<AssistantOptions>() ?? new AssistantOptions();
if (options.Model.IsSearch() || options.Model == BattleDecisionStrategy.DamageCalc)
{
    throw new InvalidOperationException(
        $"--Model must be a Gladion model (GladionV1_1_22M), not {options.Model}");
}

if (string.IsNullOrWhiteSpace(options.ShowdownDirectory))
{
    options.ShowdownDirectory = GladionToolsLocator.ShowdownDirectory;
}

if (string.IsNullOrWhiteSpace(options.MctsEnginePath))
{
    options.MctsEnginePath = GladionToolsLocator.MctsEngine;
}

Log.Configuration = new AssistantLoggingConfiguration();
var dexManager = new ShowdownDataDexManager();
await dexManager.LoadDexAsync();
var dex = new BattleDex(dexManager);

// --Model first (the searches play with it), then every other model exported to Models
var networks = Enum.GetValues<BattleDecisionStrategy>()
    .Where(strategy => strategy != BattleDecisionStrategy.DamageCalc && !strategy.IsSearch())
    .OrderBy(strategy => strategy == options.Model ? 0 : 1)
    .Select(strategy => new GladionModelOptions(strategy,
        Path.Join(AppContext.BaseDirectory, "Models", strategy.ToString())))
    .Where(model => model.Strategy == options.Model || File.Exists(model.ModelPath))
    .Select(model => new GladionNetwork(model.Strategy, new GladionOnnxModel(model), new GladionEncoderV2(model, dex)))
    .ToList();

builder.Services.AddSingleton<IBattleDex>(dex);
builder.Services.AddSingleton<IBattlesConfiguration>(options);
builder.Services.AddSingleton<IBattleMessageParser>(_ => new BattleMessageParser(dex));
builder.Services.AddSingleton(_ => new GladionActionGuard(dex));
builder.Services.AddSingleton<IShowdownSimulator>(_ => new ShowdownSimulator(options));
builder.Services.AddSingleton<IMctsEngine>(_ => new MctsEngine(options));
// Advice to a human is the best score: a draw from the mix (the one-turn search's or the deep search's) would change
// at each request. The panel shows the mix instead.
builder.Services.AddSingleton(services => new GladionTurnSearch(services.GetRequiredService<IShowdownSimulator>(),
    services.GetRequiredService<IBattleMessageParser>(), services.GetRequiredService<IMctsEngine>(),
    new GladionSearchOptions { PlayMix = false, MctsThreads = Math.Max(1, options.MctsThreads) }));
builder.Services.AddSingleton(services => new StrategyCatalog(networks,
    services.GetRequiredService<GladionTurnSearch>()));
builder.Services.AddSingleton<StrategyAnalyzer>();
builder.Services.AddSingleton<BattleAdvisor>();
builder.Services.ConfigureHttpJsonOptions(json =>
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase)));
// The extension's background page calls from its moz-extension:// origin
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy => policy
    .SetIsOriginAllowed(origin => origin.StartsWith(extensionOriginPrefix, StringComparison.Ordinal))
    .WithMethods("GET", "POST", "DELETE")
    .WithHeaders("Content-Type")));

var app = builder.Build();
app.UseCors();

app.MapGet("/status", (BattleAdvisor advisor) => advisor.GetStatus());

app.MapPost("/battles/{roomId}/frames", (string roomId, FramesRequest request, BattleAdvisor advisor) =>
    BattleAdvisor.IsBattleRoom(roomId)
        ? Results.Ok(advisor.ApplyFrames(roomId, request.Frames ?? [], request.Reset))
        : Results.BadRequest("Not a battle room"));

app.MapPost("/battles/{roomId}/analysis",
    async (string roomId, AnalysisRequest request, BattleAdvisor advisor, CancellationToken cancellationToken) =>
        BattleAdvisor.IsBattleRoom(roomId)
            ? Results.Ok(await advisor.AnalyzeAsync(roomId, request.Rqid, request.Strategy, cancellationToken))
            : Results.BadRequest("Not a battle room"));

app.MapDelete("/battles/{roomId}", (string roomId, BattleAdvisor advisor) =>
{
    advisor.Forget(roomId);
    return Results.NoContent();
});

var status = app.Services.GetRequiredService<BattleAdvisor>().GetStatus();
Log.Information("Simulator: {Simulator}; engine: {Engine}",
    string.IsNullOrWhiteSpace(options.ShowdownDirectory) ? "none" : options.ShowdownDirectory,
    string.IsNullOrWhiteSpace(options.MctsEnginePath) ? "none" : options.MctsEnginePath);
foreach (var strategy in status.Strategies)
{
    Log.Information("Tab {Label} ({Strategy}): {State}", strategy.Label, strategy.Name,
        strategy.Message ?? "on");
}

await app.RunAsync();
