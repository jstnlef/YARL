using YARL.Infrastructure.Serialization;
using YARL.Leaderboards;
using YARL.Leaderboards.Endpoints;
using YARL.Leaderboards.Catalog;
using YARL.Leaderboards.Services;

if (args is ["catalog", ..])
{
    try
    {
        if (args is ["catalog", "import", var profile, var family, var source, var destination])
        {
            var release = OfficialRelease.Import(profile, family, source, destination);
            Console.WriteLine($"Imported {release.Songs.Length} songs from {release.Tag} ({release.ReleaseId}).");
        }
        else if (args is ["catalog", "inspect", var file])
        {
            var setlist = OfficialRelease.ReadProfile(file);
            Console.WriteLine($"{setlist.Metadata.Name} ({setlist.Uuid})");
            Console.WriteLine($"{setlist.Version.Version.Tag} ({setlist.Version.Version.Uuid}), {setlist.Metadata.Songs.Length} songs");
        }
        else
        {
            throw new ArgumentException("Usage: YARL catalog inspect PROFILE or YARL catalog import PROFILE FAMILY SOURCE DESTINATION");
        }
    }
    catch (Exception error) when (error is not OutOfMemoryException)
    {
        Console.Error.WriteLine(error.Message);
        Environment.ExitCode = 1;
    }
    return;
}

var builder = WebApplication.CreateSlimBuilder(args);

builder.Services.ConfigureYarlJson();
builder.Services.AddOpenApi();
builder.Services.AddLeaderboards(builder.Configuration);

var app = builder.Build();
_ = app.Services.GetRequiredService<IOfficialSongCatalog>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    // Phase 0 accepts trusted local recordings only. No account or leaderboard writes.
    if (builder.Configuration.GetValue<bool>("Leaderboards:EnableReplayVerification"))
    {
        RegisterReplayEndpoint.Map(app);
    }
}

app.MapLeaderboards();

app.Run();

// ReSharper disable once ClassNeverInstantiated.Global
#pragma warning disable ASP0027
public partial class Program
#pragma warning restore ASP0027
{
}
