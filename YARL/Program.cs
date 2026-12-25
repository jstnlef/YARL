using Microsoft.Extensions.Options;
using YARL;
using YARL.Accounts;
using YARL.Api;
using YARL.Catalog;
using YARL.Cli;
using YARL.Provider;
using YARL.Standings;
using YARL.Verification;

if (args is ["verify-ranked", var path, var count])
{
    try
    {
        VerificationWorker.Run(path, int.Parse(count, System.Globalization.CultureInfo.InvariantCulture));
    }
    catch (OutOfMemoryException)
    {
        // Avoid allocating a response or logging in an exhausted worker.
        Environment.ExitCode = VerificationWorker.HeapLimitExitCode;
    }
    return;
}

if (args is ["catalog", ..])
{
    CatalogCommands.Run(args);
    return;
}

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseKestrelHttpsConfiguration();

builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.TypeInfoResolverChain.Insert(0, ApiJsonContext.Default));
builder.Services.AddOpenApi();
builder.Services.AddProvider(builder.Configuration, builder.Environment);
builder.Services.AddOptions<OfficialSongCatalogOptions>()
    .Bind(builder.Configuration.GetSection(OfficialSongCatalogOptions.SectionName));
builder.Services.AddSingleton<SongCatalog>();
builder.Services.AddSingleton(ValidatorVersion.ForCurrentBuild());
builder.Services.AddSingleton<ReplayVerifier>();

if (builder.Configuration["Leaderboards:StandingsDatabase"] is { Length: > 0 } database)
{
    var store = new LeaderboardDatabase(database);
    builder.Services.AddSingleton(store);
    builder.Services.AddSingleton(new StandingsStore(store));
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton<AccountStore>();
    builder.Services.AddSingleton<SubmissionAuthentication>();
    builder.Services.AddSingleton<VerificationWorker>();
    builder.Services.AddSingleton<RankedSubmission>();
    builder.Services.AddSingleton<LeaderboardEndpoints>();
    builder.Services.AddRateLimiter(ApiRateLimits.Configure);
}

var app = builder.Build();
// Validate the activated releases before serving requests.
_ = app.Services.GetRequiredService<SongCatalog>();

GetProviderInfoEndpoint.Map(app.MapGroup("/provider"));
GetSongStatusEndpoint.Map(app.MapGroup("/songs"));

var capabilities = app.Services.GetRequiredService<IOptions<ProviderMetadataOptions>>().Value.Capabilities;
if (capabilities.SupportsAccounts)
{
    _ = app.Services.GetRequiredService<AccountStore>();
    app.UseRateLimiter();
    AccountEndpoints.Map(app, capabilities.SupportsAccountRegistration);
}

if (capabilities.SupportsLeaderboardRead)
{
    app.Services.GetRequiredService<LeaderboardEndpoints>().Map(app.MapGroup("/leaderboards"));
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // The local ranked pilot assumes trusted, consented test performances.
    if (capabilities.SupportsReplayUpload)
    {
        RankedSubmissionEndpoint.Map(app);
    }
    else if (builder.Configuration.GetValue<bool>("Leaderboards:EnableReplayVerification"))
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
