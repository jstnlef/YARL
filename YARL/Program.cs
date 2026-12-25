using YARL.Api;
using YARL.Catalog;
using YARL.Cli;
using YARL.Provider;
using YARL.Standings;
using YARL.Verification;

if (args is ["catalog", ..])
{
    CatalogCommands.Run(args);
    return;
}

var builder = WebApplication.CreateSlimBuilder(args);

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, ApiJsonContext.Default));
builder.Services.AddOpenApi();
builder.Services.AddProvider(builder.Configuration);
builder.Services.AddOptions<OfficialSongCatalogOptions>()
    .Bind(builder.Configuration.GetSection(OfficialSongCatalogOptions.SectionName));
builder.Services.AddSingleton<SongCatalog>();
builder.Services.AddSingleton(ValidatorVersion.ForCurrentBuild());
builder.Services.AddSingleton<ReplayVerifier>();

if (builder.Configuration["Leaderboards:StandingsDatabase"] is { Length: > 0 } database)
{
    builder.Services.AddSingleton(new StandingsStore(database));
}

var app = builder.Build();
// Validate the activated releases before serving requests.
_ = app.Services.GetRequiredService<SongCatalog>();

GetProviderInfoEndpoint.Map(app.MapGroup("/provider"));
GetSongStatusEndpoint.Map(app.MapGroup("/songs"));

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Phase 0 accepts trusted local recordings only. No account or leaderboard writes.
    if (builder.Configuration.GetValue<bool>("Leaderboards:EnableReplayVerification"))
    {
        SubmitReplayEndpoint.Map(app);
    }
}

app.Run();

// ReSharper disable once ClassNeverInstantiated.Global
#pragma warning disable ASP0027
public partial class Program
#pragma warning restore ASP0027
{
}
