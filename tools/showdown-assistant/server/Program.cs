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

// The local server behind the Firefox extension: it follows the player's battles with the bot's own tracker and
// scores each decision with a Gladion model (see ../README.md)
const string extensionOriginPrefix = "moz-extension://";

var builder = WebApplication.CreateBuilder(args);
var options = builder.Configuration.Get<AssistantOptions>() ?? new AssistantOptions();
if (options.Model.IsSearch() || options.Model == BattleDecisionStrategy.DamageCalc)
{
    throw new InvalidOperationException(
        $"--Model must be a Gladion model (GladionV1_22M), not {options.Model}");
}

Log.Configuration = new AssistantLoggingConfiguration();
var dexManager = new ShowdownDataDexManager();
await dexManager.LoadDexAsync();
var dex = new BattleDex(dexManager);
var modelOptions = new GladionModelOptions(options.Model,
    Path.Join(AppContext.BaseDirectory, "Models", options.Model.ToString()));

builder.Services.AddSingleton<IBattleDex>(dex);
builder.Services.AddSingleton(modelOptions);
builder.Services.AddSingleton<IBattlesConfiguration>(options);
builder.Services.AddSingleton<IBattleMessageParser>(_ => new BattleMessageParser(dex));
builder.Services.AddSingleton<IGladionModel>(_ => new GladionOnnxModel(modelOptions));
builder.Services.AddSingleton<IGladionEncoder>(_ => new GladionEncoderV2(modelOptions, dex));
builder.Services.AddSingleton(_ => new GladionActionGuard(dex));
builder.Services.AddSingleton<IShowdownSimulator>(_ => new ShowdownSimulator(options));
builder.Services.AddSingleton<IMctsEngine>(_ => new MctsEngine(options));
// Advice to a human is the best score: a draw from the mix (the one-turn search's or the deep search's) would change
// at each request
builder.Services.AddSingleton(services => new GladionTurnSearch(services.GetRequiredService<IShowdownSimulator>(),
    services.GetRequiredService<IBattleMessageParser>(), services.GetRequiredService<IMctsEngine>(),
    new GladionSearchOptions { PlayMix = false }));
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

app.MapPost("/battles/{roomId}/search",
    async (string roomId, SearchRequest request, BattleAdvisor advisor, CancellationToken cancellationToken) =>
        BattleAdvisor.IsBattleRoom(roomId)
            ? Results.Ok(await advisor.SearchAsync(roomId, request.Rqid, cancellationToken))
            : Results.BadRequest("Not a battle room"));

app.MapDelete("/battles/{roomId}", (string roomId, BattleAdvisor advisor) =>
{
    advisor.Forget(roomId);
    return Results.NoContent();
});

// Load the model now rather than on the first battle
var status = app.Services.GetRequiredService<BattleAdvisor>().GetStatus();
app.Services.GetRequiredService<IGladionEncoder>();
var deepSearch = app.Services.GetRequiredService<GladionTurnSearch>().IsDeepAvailable;
Log.Information("{Model} {State}; one-turn search {Search}; deep search {DeepSearch}", status.Model,
    status.Loaded ? "loaded" : "NOT loaded", status.CanSearch ? "on" : "off (no --ShowdownDirectory)",
    deepSearch ? "on" : "off (no --MctsEnginePath)");

await app.RunAsync();
