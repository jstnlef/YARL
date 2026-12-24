using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using YARG.Core;
using YARG.Core.Engine.Guitar;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARL.Leaderboards.Configuration;
using YARL.Leaderboards.Contracts;

namespace YARL.Tests.Leaderboards.Endpoints;

public sealed class ReplayVerificationTests(TestLeaderboardApiFactory factory)
    : IClassFixture<TestLeaderboardApiFactory>, IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    public void Dispose() => _root.Delete(true);

    [Fact]
    public async Task VerificationRequiresOptIn()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/replay/register", null, _token);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public async Task RecalculatesEachSlotEvenWhenTheBandTotalMatches(int count, bool swapPoints)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, count, swapPoints);
        using var server = Configure(song.Hash.ToString());
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<ApiEnvelope<ReplayVerification>>(_token))!.Data;

        Assert.Equal(count, result.Players.Length);
        Assert.Equal(result.RecordedBandScore, result.CalculatedBandScore);
        Assert.True(result.CalculatedBandScore > 0);
        Assert.Equal(!swapPoints, result.ScoreVerified);
        Assert.All(result.Players, player => Assert.Equal(!swapPoints, player.StatsMatch));
        Assert.Equal(swapPoints ? "ineligible" : "indeterminate", result.Eligibility);
        Assert.Contains("session_history_unavailable", result.Reasons);
        Assert.Contains("ownership_unverified", result.Reasons);
    }

    [Theory]
    [InlineData(-1, 0, "unsupported_replay_version")]
    [InlineData(1, 0, "unsupported_replay_version")]
    [InlineData(0, -1, "unsupported_engine_version")]
    [InlineData(0, 1, "unsupported_engine_version")]
    [InlineData(-1, -1, "unsupported_replay_version")]
    public async Task RequiresCurrentVersionsBeforeCatalogLookup(int formatDelta, int engineDelta, string error)
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(28));
        var header = bytes.AsSpan(32, length);
        BinaryPrimitives.WriteInt32LittleEndian(header, ReplayIO.REPLAY_VERSIONS.CURRENT + formatDelta);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], ReplayIO.ENGINE_VERSION + engineDelta);
        SHA1.HashData(header, bytes.AsSpan(8, 20));

        using var server = Configure(TestLeaderboardApiFactory.UnknownSongHash);
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(error, await response.Content.ReadAsStringAsync(_token));
    }

    [Theory]
    [InlineData("invalid_replay")]
    [InlineData("unofficial_song")]
    [InlineData("chart_unavailable")]
    [InlineData("replay_only_required")]
    public async Task RejectsInvalidSubmissions(string error)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 1, false);
        if (error == "invalid_replay") bytes[^1] ^= 1;
        if (error == "chart_unavailable") File.Delete(Path.Combine(_root.FullName, "notes.chart"));
        using var server = Configure(error == "unofficial_song" ? TestLeaderboardApiFactory.UnknownSongHash : song.Hash.ToString());
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes, error == "replay_only_required");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(error, await response.Content.ReadAsStringAsync(_token));
    }

    private WebApplicationFactory<Program> Configure(string hash) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:EnableReplayVerification", "true");
            builder.ConfigureServices(services => services.PostConfigure<OfficialSongCatalogOptions>(options =>
            {
                options.ChartDirectory = _root.FullName;
                options.Songs[0].SongHash = hash;
            }));
        });

    private async Task<HttpResponseMessage> Upload(HttpClient client, byte[] bytes, bool extraFile = false)
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("replayOnly"), "reqType");
        form.Add(new ByteArrayContent(bytes), "replayFile", "test.replay");
        if (extraFile) form.Add(new ByteArrayContent([1]), "chartFile", "notes.chart");
        return await client.PostAsync("/replay/register", form, _token);
    }

    private SongEntry CreateSong()
    {
        var directory = _root.FullName;
        File.WriteAllText(Path.Combine(directory, "song.ini"), "[song]\nname = Test\nsong_length = 5000\n");
        File.WriteAllBytes(Path.Combine(directory, "song.ogg"), []);
        File.WriteAllText(Path.Combine(directory, "notes.chart"), """
            [Song]
            {
              Resolution = 192
              Name = "Test"
            }
            [SyncTrack]
            {
              0 = TS 4
              0 = B 120000
            }
            [ExpertSingle]
            {
              384 = N 0 0
              768 = N 0 0
            }
            """);
        return CacheHandler.RunScan(false, Path.Combine(directory, "cache.bin"),
            Path.Combine(directory, "bad.txt"), false, [directory]).Entries.Single().Value.Single();
    }

    private byte[] CreateReplay(SongEntry song, int count, bool swapPoints)
    {
        var frames = new ReplayFrame[count];
        for (var i = 0; i < count; i++)
        {
            var profile = new YargProfile
            {
                Name = $"Guest {i}", CurrentInstrument = Instrument.FiveFretGuitar,
                CurrentDifficulty = Difficulty.Expert, EnginePreset = EnginePreset.Default.Id
            };
            var parameters = EnginePreset.Default.FiveFretGuitar.Create(
                [.06f,.12f,.2f,.47f,.78f,1.15f], [.05f,.1f,.2f,.35f,.65f,.95f], false);
            parameters.SongSpeed = parameters.HitWindow.Scale = 1;
            frames[i] = new ReplayFrame(profile, parameters, new GuitarStats(),
                [GameInput.Create(.95, GuitarAction.Fret1, true), GameInput.Create(1, GuitarAction.StrumDown, true)]);
        }
        var info = new ReplayInfo("", "", ReplayIO.REPLAY_VERSIONS.CURRENT, ReplayIO.ENGINE_VERSION,
            default, "", "", "", song.Hash, default, 1, 5, 0, default, [], false, []);
        var data = new ReplayData(new(), new(), new(), true, frames, []);
        var results = ReplayAnalyzer.AnalyzeReplay(song.LoadChart()!, info, data);
        var summaries = new ReplayStats[count];
        for (var i = 0; i < count; i++)
        {
            var frame = frames[i];
            var stats = (GuitarStats)results[i].ResultStats;
            frames[i] = new ReplayFrame(frame.Profile, frame.EngineParameters, stats, frame.Inputs);
            var summary = new GuitarStats(stats);
            if (swapPoints) summary.CommittedScore += i == 0 ? 1 : -1;
            summaries[i] = new GuitarReplayStats(frame.Profile.Name, false, summary);
        }
        var (success, saved) = ReplayIO.TrySerialize(_root.FullName, song, 1, 5,
            summaries.Sum(s => s.Score), default, [], false, summaries, data);
        Assert.True(success);
        return File.ReadAllBytes(saved.FilePath);
    }
}
