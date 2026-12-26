using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using YARG.Core;
using YARL.Accounts;
using YARL.Api;
using YARL.Catalog;
using YARL.Standings;
using YARL.Verification;

namespace YARL.Tests.Api;

public sealed class StandingsReadTests(TestApiFactory factory) : IClassFixture<TestApiFactory>, IDisposable
{
    private const string Song = TestApiFactory.KnownSongHash;
    private const string Solo = $"/leaderboards/song/{Song}/solo?gameMode=FiveFretGuitar&instrument=FiveFretBass&difficulty=Expert";
    private const string Band = $"/leaderboards/song/{Song}/band";
    private const string Summary = "/leaderboards/me/summary";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly Clock _clock = new();
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    public void Dispose() => _root.Delete(true);

    private WebApplicationFactory<Program> Provider(bool accounts = true, bool band = true) =>
        factory.WithWebHostBuilder(builder =>
        {
            const string flags = "Leaderboards:Provider:Capabilities:";
            builder.UseSetting("Leaderboards:StandingsDatabase", Path.Combine(_root.FullName, "provider.sqlite"));
            builder.UseSetting(flags + "SupportsLeaderboardRead", "true");
            builder.UseSetting(flags + "SupportsAccounts", accounts.ToString());
            builder.UseSetting(flags + "SupportsBand", band.ToString());
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(_clock));
        });

    private static void Record(StandingsStore store, int score, params Session?[] slots)
    {
        var validator = ValidatorVersion.ForCurrentBuild();
        var players = slots.Select((_, i) => new PlayerAssessment(i, Instrument.FiveFretBass,
            GameMode.FiveFretGuitar, Difficulty.Expert, score, score, 0, 0, true, null)).ToArray();
        var total = score * slots.Length;
        ExpertReference reference = slots.Length > 1 ? new ExpertScore(500) : new NotApplicable();
        var request = new SubmissionIdentity(Guid.NewGuid(), RandomNumberGenerator.GetBytes(32), new byte[32],
            [.. slots.Select(s => s?.Account.AccountId)]);
        store.Record(request, new(new SongHash(Song), new string('a', 64), validator.ReplayVersion,
            validator.EngineVersion, validator, true, total, total, 0, reference, players,
            new(EligibilityStatus.Eligible, [])));
    }

    private static async Task<StandingsResponse> Read(HttpClient client, string url)
    {
        var page = await client.GetFromJsonAsync<ApiEnvelope<StandingsResponse>>(url, Token);
        Assert.True(page!.Success);
        return page.Data;
    }

    private static async Task Error(HttpClient client, string url, int status, string code)
    {
        using var response = await client.GetAsync(url, Token);
        Assert.Equal(status, (int) response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Token);
        Assert.Equal(code, problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task PublicReadsAreIndependentOfUploadAccountsAndBandSupport()
    {
        using var disabled = factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await disabled.GetAsync(Solo, Token)).StatusCode);
        using var server = Provider(accounts: false, band: false);
        using var client = server.CreateClient();
        var info = await client.GetFromJsonAsync<ApiEnvelope<ProviderInfoResponse>>("/provider/info", Token);
        Assert.True(info!.Data.Capabilities.SupportsLeaderboardRead);
        Assert.NotNull(info.Data.EnginePresets);
        Assert.Equal(["Default"], info.Data.EnginePresets);
        Assert.False(info.Data.Capabilities.SupportsReplayUpload);
        Assert.Empty((await Read(client, Solo)).Entries);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Band, Token)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(Summary, Token)).StatusCode);
    }

    [Fact]
    public async Task ValidatesBoardShapeAndValues()
    {
        using var server = Provider();
        using var client = server.CreateClient();
        foreach (var url in new[] { Solo + "&limit=0", Solo + "&limit=101", Solo + "&limit=2&limit=3",
                     Solo + "&enginePreset=", Solo + "&enginePreset=default", Solo + "&enginePreset=Casual",
                     Solo + "&enginePreset=Default&enginePreset=Default", Band + "?enginePreset=Default",
                     Solo.Replace("FiveFretGuitar", "0"), Solo.Replace("Expert", "expert"),
                     Solo.Replace("FiveFretBass", "ProKeys"), Solo + "&vocalSelection=Solo",
                     Solo.Replace("Expert", "ExpertPlus") })
        {
            await Error(client, url, 400, "invalid_board");
        }
        var vocals = Solo.Replace("FiveFretGuitar", "Vocals").Replace("FiveFretBass", "Harmony");
        await Error(client, vocals, 400, "invalid_board");
        await Error(client, vocals + "&vocalSelection=Solo", 400, "invalid_board");
        Assert.Empty((await Read(client, vocals + "&vocalSelection=Harm2")).Entries);
        Assert.Empty((await Read(client, Solo.Replace("FiveFretGuitar", "ProKeys"))).Entries);
        await Error(client, Band.Replace(Song, "bad"), 400, "invalid_song_hash");
        await Error(client, Band.Replace(Song, TestApiFactory.UnknownSongHash), 404, "board_not_found");
        await Error(client, Solo + "&cursor=invalid", 400, "invalid_cursor");
    }

    [Fact]
    public async Task SummaryRequiresSecureTransportAndFiltersByActiveCatalogAndBandSupport()
    {
        using var server = Provider();
        using var http = server.CreateClient();
        await Error(http, Summary, 403, "https_required");
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var store = server.Services.GetRequiredService<StandingsStore>();
        Record(store, 300, alice);
        Record(store, 200, alice, null);

        HttpClient SignedIn(WebApplicationFactory<Program> provider)
        {
            var client = provider.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost") });
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.Token);
            return client;
        }

        using var original = SignedIn(server);
        Assert.Equal(2, (await Read(original, Summary)).Entries.Length);
        await Error(original, Summary + "?enginePreset=Default", 400, "invalid_board");
        await Error(original, Summary + "?songHash=bad", 400, "invalid_song_hash");
        await Error(original, Summary + "?songHash=" + TestApiFactory.UnknownSongHash, 404, "board_not_found");

        using var solo = Provider(band: false);
        using var soloClient = SignedIn(solo);
        Assert.Equal(300, Assert.Single((await Read(soloClient, Summary)).Entries).Score);

        using var removed = server.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.PostConfigure<OfficialSongCatalogOptions>(options => options.Songs.Clear())));
        using var after = SignedIn(removed);
        Assert.Empty((await Read(after, Summary)).Entries);
        await Error(after, Summary + "?songHash=" + Song, 404, "board_not_found");
    }

    [Fact]
    public async Task StablePagesAndAccountBoundPersonalResults()
    {
        using var server = Provider();
        using var client = server.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new("https://localhost") });
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var store = server.Services.GetRequiredService<StandingsStore>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        Record(store, 300, alice);
        Record(store, 200, bob);
        Record(store, 210, alice, null, bob);
        Record(store, 120, alice, null);
        var first = await Read(client, Solo + "&limit=1");
        Assert.Equal("Alice", Assert.Single(first.Entries).Slots.Single().Account!.DisplayName);
        Assert.Equal("Default", first.Entries[0].EnginePreset);
        Assert.Null(first.Entries[0].ReplayUrl);
        Assert.NotNull(first.NextCursor);
        var next = "&cursor=" + first.NextCursor;
        Record(store, 400, bob);
        var last = await Read(client, Solo + "&enginePreset=Default" + next);
        Assert.Null(last.NextCursor);
        Assert.Equal(200, Assert.Single(last.Entries).Score);
        Assert.Equal(2, last.Entries[0].Rank);
        await Error(client, Band + "?cursor=" + first.NextCursor, 400, "invalid_cursor");
        var band = await Read(client, Band);
        Assert.Equal(630, band.Entries[0].Score);
        Assert.Equal(500, band.Entries[0].ExpertReferenceScore);
        Assert.Null(band.Entries[0].Slots[1].Account);
        await Error(client, Summary, 401, "session_expired");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.Token);
        var personal = await Read(client, Summary + "?limit=1");
        Assert.Equal(240, Assert.Single(personal.Entries).Score);
        var more = "?cursor=" + personal.NextCursor;
        Assert.Equal([630L, 300L], (await Read(client, Summary + more)).Entries.Select(x => x.Score));
        await Error(client, Summary + more + "&songHash=" + Song, 400, "invalid_cursor");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bob.Token);
        await Error(client, Summary + more, 400, "invalid_cursor");
        Assert.Equal([400L, 630L], (await Read(client, Summary + "?songHash=" + Song)).Entries.Select(x => x.Score));
        _clock.Now = _clock.Now.AddMinutes(16);
        await Error(client, Solo + next, 409, "cursor_expired");
        accounts.Logout(bob.Token);
        await Error(client, Summary, 401, "session_expired");
    }
}
