using System.Net;
using System.Net.Http.Json;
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
        using var wrong = SubmissionRequest.Create(status!.Data, key, Ruleset, Claims(alice), solo, changed);
        await AssertProblem(await client.SendAsync(wrong, _token), HttpStatusCode.BadRequest,
            "scoring_chart_mismatch", field: "scoringChart");

        using var correct = SubmissionRequest.Create(status.Data, key, Ruleset, Claims(alice), solo, complete);
        await Receipt(await client.SendAsync(correct, _token), "credited");
        using var conflict = SubmissionRequest.Create(status.Data, key, Ruleset, Claims(alice), solo, changed);
        await AssertProblem(await client.SendAsync(conflict, _token), HttpStatusCode.Conflict, "idempotency_conflict");

        using var second = SubmissionRequest.Create(status.Data, Guid.NewGuid(), Ruleset, Claims(alice, null), band, complete);
        await Receipt(await client.SendAsync(second, _token), "credited");
    }
}
