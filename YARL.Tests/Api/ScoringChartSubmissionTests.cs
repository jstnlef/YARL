using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using YARG.Core;
using YARG.Core.Replays;
using YARL.Accounts;
using YARL.Api;
using YARL.Experiments;
using static YARL.Tests.Api.SubmissionAuthenticationTests;

namespace YARL.Tests.Api;

public sealed partial class ReplayVerificationTests
{
    [Fact]
    public async Task SongMetadataIsOptionalAndCannotChangeCatalogIdentityOrRetryResults()
    {
        var song = CreateSong(metadata: "album = Café\nyear = 2008\ngenre = Rock\nicon = sample\nplaylist = Local\n");
        var replay = CreateReplay(song, 1, false);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var url = $"/songs/{song.Hash}/status";
        var status = (await client.GetFromJsonAsync<ApiEnvelope<SongStatusResponse>>(url, _token))!.Data;
        var key = Guid.NewGuid();
        var metadata = SubmissionRequest.MetadataFor(song);
        Assert.Null(metadata.Playlist);
        metadata = SubmissionRequest.MetadataFor(song, "Set One");
        Assert.Equal(new SongDisplayMetadata("Café", "2008", "Rock", "sample", "Set One"), metadata);

        using var request = SubmissionRequest.Create(status, key, Claims(alice), replay, _scoringChart,
            songMetadata: metadata);
        var form = Assert.IsType<MultipartFormDataContent>(request.Content);
        var part = Assert.Single(form, p => p.Headers.ContentDisposition!.Name!.Trim('"') == "songMetadata");
        Assert.Equal("application/json", part.Headers.ContentType!.MediaType);
        var json = await part.ReadFromJsonAsync<JsonElement>(_token);
        Assert.Equal("Café", json.GetProperty("album").GetString());
        Assert.Equal("2008", json.GetProperty("year").GetString());
        Assert.Equal("Rock", json.GetProperty("genre").GetString());
        Assert.Equal("sample", json.GetProperty("source").GetString());
        Assert.Equal("Set One", json.GetProperty("playlist").GetString());

        var original = await Receipt(await client.SendAsync(request, _token), "credited");
        using var oversized = SubmissionRequest.Create(status, key, Claims(alice), replay, _scoringChart,
            songMetadata: new SongDisplayMetadata(Album: new string('é', SongDisplayMetadata.MaxBytes)));
        var without = await Receipt(await client.SendAsync(oversized, _token), "credited");
        Assert.True(JsonElement.DeepEquals(original, without));
        using var changed = SubmissionRequest.Create(status, key, Claims(alice), replay, _scoringChart,
            songMetadata: new SongDisplayMetadata(Source: "changed"));
        var retry = await Receipt(await client.SendAsync(changed, _token), "credited");
        Assert.True(JsonElement.DeepEquals(original, retry));
        Assert.Equal(status, (await client.GetFromJsonAsync<ApiEnvelope<SongStatusResponse>>(url, _token))!.Data);
    }

    [Fact]
    public async Task InvalidSongMetadataLeavesSubmissionKeyAvailable()
    {
        var replay = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        var claims = Claims(alice);
        foreach (var json in new[]
        {
            "{", "null", "[]", """{"year":2008}""", """{"path":"private"}""",
            """{"album":"first","album":"second"}""", "{}".PadRight(SongDisplayMetadata.MaxBytes + 1)
        })
        {
            await AssertProblem(await Submit(client, key, replay, claims, change: form =>
                form.Add(new StringContent(json, Encoding.UTF8, "application/json"), "songMetadata")),
                HttpStatusCode.BadRequest, "invalid_form", field: "songMetadata");
        }
        await AssertProblem(await Submit(client, key, replay, claims, change: form =>
            form.Add(new StringContent("{}"), "songMetadata")), HttpStatusCode.BadRequest, "invalid_form", field: "songMetadata");
        await Receipt(await Submit(client, key, replay, claims), "credited");
    }

    [Fact]
    public async Task OneManifestPinCoversSoloAndBandEvenAfterTheReleaseFilesAreRemoved()
    {
        var song = CreateSong();
        var solo = CreateReplay(song, 1, false);
        var band = CreateReplay(song, 2, false, activate: true);
        var chart = song.LoadChart()!;
        var complete = ScoringChartIO.Serialize(chart);
        chart.FiveFretGuitar.RemoveDifficulty(Difficulty.Easy);
        var changed = ScoringChartIO.Serialize(chart);
        using var server = RankedProvider();
        File.Delete(Path.Combine(_root.FullName, "notes.chart"));
        File.Delete(Path.Combine(_root.FullName, "song.ini"));

        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var status = await client.GetFromJsonAsync<ApiEnvelope<SongStatusResponse>>($"/songs/{song.Hash}/status", _token);
        var key = Guid.NewGuid();
        using var wrong = SubmissionRequest.Create(status!.Data, key, Claims(alice), solo, changed);
        await AssertProblem(await client.SendAsync(wrong, _token), HttpStatusCode.BadRequest,
            "scoring_chart_mismatch", field: "scoringChart");

        using var correct = SubmissionRequest.Create(status.Data, key, Claims(alice), solo, complete);
        await Receipt(await client.SendAsync(correct, _token), "credited");
        using var conflict = SubmissionRequest.Create(status.Data, key, Claims(alice), solo, changed);
        await AssertProblem(await client.SendAsync(conflict, _token), HttpStatusCode.Conflict, "idempotency_conflict");

        using var second = SubmissionRequest.Create(status.Data, Guid.NewGuid(), Claims(alice, null), band, complete);
        await Receipt(await client.SendAsync(second, _token), "credited");
    }
}
