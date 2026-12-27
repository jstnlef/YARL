using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using YARG.Core;
using YARG.Core.Replays;
using YARL.Accounts;
using YARL.Api;
using YARL.Catalog;
using YARL.Standings;
using YARL.Verification;
using static YARL.Tests.Api.SubmissionAuthenticationTests;

namespace YARL.Tests.Api;

public sealed partial class ReplayVerificationTests
{
    private const string RankedFlag = "Leaderboards:Provider:Capabilities:SupportsReplayUpload";
    private const string AccountsFlag = "Leaderboards:Provider:Capabilities:SupportsAccounts";
    private string Release => Path.Combine(_root.FullName, "release");

    private WebApplicationFactory<Program> RankedProvider()
    {
        OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, Release);
        return factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:StandingsDatabase", Path.Combine(_root.FullName, "standings.sqlite"));
            builder.UseSetting(AccountsFlag, "true");
            builder.UseSetting(RankedFlag, "true");
            builder.ConfigureServices(services => services.PostConfigure<OfficialSongCatalogOptions>(options =>
            {
                options.Songs.Clear();
                options.ReleaseDirectories = [Release];
            }));
        });
    }

    private async Task<HttpResponseMessage> Submit(HttpClient client, Guid key, byte[] bytes, byte[] claims,
        bool fileFirst = false, Action<MultipartFormDataContent>? change = null,
        bool omitChart = false)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        if (fileFirst)
        {
            form.Add(file, "replayFile", "attempt.replay");
        }
        if (!omitChart)
        {
            var chart = new ByteArrayContent(_scoringChart);
            chart.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(chart, "scoringChart", "scoring.bin");
        }
        var participants = new ByteArrayContent(claims);
        participants.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        form.Add(participants, "participants");
        if (!fileFirst)
        {
            form.Add(file, "replayFile", "attempt.replay");
        }
        change?.Invoke(form);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/submissions") { Content = form };
        request.Headers.Add("Idempotency-Key", key.ToString());
        return await client.SendAsync(request, _token);
    }

    private async Task<JsonElement> Receipt(HttpResponseMessage response, string outcome)
    {
        var json = await response.Content.ReadFromJsonAsync<JsonElement>(_token);
        Assert.True(response.IsSuccessStatusCode, json.ToString());
        Assert.True(json.GetProperty("success").GetBoolean());
        var data = json.GetProperty("data");
        var result = Assert.Single(data.GetProperty("results").EnumerateArray());
        Assert.Equal(outcome, result.GetProperty("outcome").GetString());
        return data;
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    [InlineData(true, null, false)]
    public async Task PublishingRequiresEveryParticipant(bool aliceOptIn, bool? bobOptIn, bool expected)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 2, false);
        using var ranked = RankedProvider();
        using var server = ranked.WithWebHostBuilder(builder =>
            builder.UseSetting("Leaderboards:Provider:Capabilities:SupportsLeaderboardRead", "true"));
        using var client = server.CreateClient();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        byte[] Participants(bool first, bool? second) => JsonSerializer.SerializeToUtf8Bytes(new object?[]
        {
            new { accountId = alice.Account.AccountId, token = alice.Token, publishReplay = first },
            second == null ? null : new { accountId = bob.Account.AccountId, token = bob.Token, publishReplay = second }
        });

        var claims = Participants(aliceOptIn, bobOptIn);
        var data = await Receipt(await Submit(client, key, bytes, claims), "credited");
        var entry = data.GetProperty("results")[0].GetProperty("standing");
        Assert.Equal(expected, entry.TryGetProperty("replayUrl", out var link));
        var path = $"leaderboards/replays/{entry.GetProperty("entryId").GetString()}";
        if (expected)
        {
            Assert.Equal(path, link.GetString());
            Assert.Equal(bytes, await client.GetByteArrayAsync(path, _token));
        }
        else
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(path, _token)).StatusCode);
        }
        if (bobOptIn != null)
        {
            await AssertProblem(await Submit(client, key, bytes, Participants(!expected, !expected)),
                HttpStatusCode.Conflict, "idempotency_conflict");
        }
    }

    [Fact]
    public async Task RankedBandRetryAuthenticatesEverySlotAndRestoresOriginalDecision()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 3, false, activate: true);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var store = server.Services.GetRequiredService<StandingsStore>();
        var password = Guid.NewGuid().ToString();
        var alice = accounts.Register("Alice", password)!;
        var bob = accounts.Register("Bob", password)!;
        var key = Guid.NewGuid();
        var hash = song.Hash.ToString().ToLowerInvariant();
        var board = new Board(new SongHash(hash));

        var provider = await client.GetFromJsonAsync<ApiEnvelope<ProviderInfoResponse>>("/provider/info", _token);
        Assert.True(provider!.Data.Capabilities.SupportsReplayUpload);
        var status = await client.GetFromJsonAsync<ApiEnvelope<SongStatusResponse>>($"/songs/{hash}/status", _token);
        Assert.True(status!.Data.SubmissionAllowed);
        await AssertProblem(await Submit(client, key, bytes, Claims(alice, bob)), HttpStatusCode.Forbidden, "invalid_claims");
        Assert.Empty(store.ReadBoard(board).Entries);

        var data = await Receipt(await Submit(client, key, bytes, Claims(alice, null, bob)), "credited");
        var result = data.GetProperty("results")[0];
        Assert.Equal(JsonValueKind.Null, result.GetProperty("slot").ValueKind);
        Assert.True(result.GetProperty("personalBest").GetBoolean());
        Assert.Equal(hash, data.GetProperty("songHash").GetString());
        var standing = result.GetProperty("standing");
        Assert.Equal(hash, standing.GetProperty("songHash").GetString());
        Assert.Equal(_liveScore, standing.GetProperty("score").GetInt64());
        Assert.False(standing.TryGetProperty("enginePreset", out _));
        Assert.False(standing.TryGetProperty("replayUrl", out _));
        Assert.True(standing.GetProperty("expertReferenceScore").GetInt64() > 0);
        var slots = standing.GetProperty("slots");
        Assert.Equal(alice.Account.AccountId, slots[0].GetProperty("account").GetProperty("accountId").GetString());
        Assert.Equal(JsonValueKind.Null, slots[1].GetProperty("account").ValueKind);
        Assert.Equal("Bob", slots[2].GetProperty("account").GetProperty("displayName").GetString());

        Assert.True(accounts.Logout(bob.Token));
        var expired = await Submit(client, key, bytes, Claims(alice, null, bob));
        var problem = await AssertProblem(expired, HttpStatusCode.Unauthorized, "session_expired");
        Assert.Equal("session_expired", problem.GetProperty("errors").GetProperty("participants[2].token")[0].GetString());
        foreach (var session in new[] { alice, bob })
        {
            Assert.DoesNotContain(session.Token, problem.ToString());
            Assert.DoesNotContain(session.Account.AccountId, problem.ToString());
        }

        var renewed = accounts.Login("Bob", password)!;
        accounts.Update(renewed.Token, "Robert");
        File.Delete(Path.Combine(Release, "catalog.json"));
        var retry = await Receipt(await Submit(client, key, bytes, Claims(alice, null, renewed),
            fileFirst: true, change: form => form.Add(new StringContent("next"), "gameVersion")), "credited");
        Assert.Equal(data.GetProperty("submissionId").GetString(), retry.GetProperty("submissionId").GetString());
        Assert.Equal("Robert", retry.GetProperty("results")[0].GetProperty("standing").GetProperty("slots")[2]
            .GetProperty("account").GetProperty("displayName").GetString());
        foreach (var response in new[]
        {
            await Submit(client, key, bytes, Claims(alice, renewed, null)),
            await Submit(client, key, bytes, Claims(alice, null, null)),
            await Submit(client, key, [1], Claims(alice, null, renewed))
        })
        {
            await AssertProblem(response, HttpStatusCode.Conflict, "idempotency_conflict");
        }
        Assert.Single(store.ReadBoard(board).Entries);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SoloDecisionsSurviveValidatorChangeWithoutReverification(bool rejected)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 1, rejected);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        var outcome = rejected ? "rejected" : "credited";
        var data = await Receipt(await Submit(client, key, bytes, Claims(alice), fileFirst: true,
            change: form => form.Add(new StringContent("original-build"), "gameVersion")), outcome);
        Assert.Equal(song.Hash.ToString().ToLowerInvariant(), data.GetProperty("songHash").GetString());
        var result = data.GetProperty("results")[0];
        Assert.Equal(0, result.GetProperty("slot").GetInt32());
        if (rejected)
        {
            Assert.False(result.TryGetProperty("standing", out _));
            Assert.False(result.TryGetProperty("personalBest", out _));
            Assert.Contains("score_or_stats_mismatch", result.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()));
        }
        else
        {
            var standing = result.GetProperty("standing");
            Assert.Equal("Default", standing.GetProperty("enginePreset").GetString());
            Assert.False(standing.TryGetProperty("replayUrl", out _));
            Assert.False(standing.TryGetProperty("expertReferenceScore", out _));
            Assert.False(standing.GetProperty("slots")[0].TryGetProperty("vocalSelection", out _));
            Assert.Equal(1, standing.GetProperty("rank").GetInt32());
        }

        using var updated = server.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton(ValidatorVersion.ForCurrentBuild() with { EngineVersion = 999 })));
        using var other = updated.CreateClient();
        var retry = await Receipt(await Submit(other, key, bytes, Claims(alice),
            change: form => form.Add(new StringContent("new-build"), "gameVersion")), outcome);
        Assert.True(JsonElement.DeepEquals(data, retry));
        using var db = updated.Services.GetRequiredService<LeaderboardDatabase>().Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT game_version FROM submissions WHERE request_key = $key";
        command.Parameters.AddWithValue("$key", key);
        Assert.Equal("original-build", command.ExecuteScalar());
        await AssertProblem(await Submit(other, Guid.NewGuid(), bytes, Claims(alice)),
            HttpStatusCode.Conflict, "replay_already_submitted");
    }

    [Fact]
    public async Task UnresolvedBandAndInvalidReplayLeaveKeyAvailable()
    {
        var song = CreateSong(Difficulty.Hard);
        var band = CreateReplay(song, 2, false, firstDifficulty: Difficulty.Hard, otherDifficulty: Difficulty.Hard);
        var solo = CreateReplay(song, 1, false, firstDifficulty: Difficulty.Hard);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        await AssertProblem(await Submit(client, key, band, Claims(alice, null)),
            HttpStatusCode.UnprocessableEntity, "eligibility_unresolved");
        await AssertProblem(await Submit(client, key, [1], Claims(alice)), HttpStatusCode.BadRequest, "invalid_replay");
        await Receipt(await Submit(client, key, solo, Claims(alice)), "credited");
    }

    [Fact]
    public async Task MalformedOrOversizedUploadsNeverConsumeAKey()
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var claims = Claims(alice);
        var key = Guid.NewGuid();
        foreach (var response in new[]
        {
            await Submit(client, Guid.Empty, bytes, claims),
            await Submit(client, key, [], claims),
            await Submit(client, key, bytes, claims, omitChart: true),
            await Submit(client, key, bytes, claims, change: form =>
                form.Add(new ByteArrayContent([1]), "scoringChart", "scoring.bin")),
            await Submit(client, key, bytes, claims, omitChart: true, change: form =>
                form.Add(new StringContent("wrong type"), "scoringChart")),
            await Submit(client, key, bytes, new byte[16385]),
            await Submit(client, key, bytes, claims, change: form =>
                form.Add(new StringContent(new string('x', 1025)), "gameVersion")),
            await Submit(client, key, bytes, claims, change: form => form.Add(new StringContent("[]"), "participants")),
            await Submit(client, key, bytes, claims, change: form => form.Add(new StringContent("x"), "extra"))
        })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var json = await response.Content.ReadFromJsonAsync<JsonElement>(_token);
            Assert.Equal("invalid_form", json.GetProperty("code").GetString());
        }
        var original = _scoringChart;
        _scoringChart = new byte[ScoringChartIO.MaxBytes + 1];
        await AssertProblem(await Submit(client, key, bytes, claims),
            HttpStatusCode.RequestEntityTooLarge, "scoring_chart_too_large");
        _scoringChart = original;
        await AssertProblem(await Submit(client, key, new byte[ReplayVerifier.MaxReplayBytes + 1], claims),
            HttpStatusCode.RequestEntityTooLarge, "replay_too_large");
        await Receipt(await Submit(client, key, bytes, claims), "credited");
    }

    [Fact]
    public async Task InvalidRosterFailsBeforeChartValidationAndMismatchCanBeRetried()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 1, false);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        _scoringChart[0] ^= 1;
        await AssertProblem(await Submit(client, key, bytes, Claims(alice, null)),
            HttpStatusCode.Forbidden, "invalid_claims");
        await AssertProblem(await Submit(client, key, bytes, Claims(alice)),
            HttpStatusCode.BadRequest, "scoring_chart_mismatch", field: "scoringChart");
        _scoringChart[0] ^= 1;
        await Receipt(await Submit(client, key, bytes, Claims(alice)), "credited");
    }

    [Fact]
    public async Task RankedPilotRefusesBrowserRequestsAndAnUploaderToken()
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var alice = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        client.DefaultRequestHeaders.Add("Origin", "https://example.org");
        await AssertProblem(await Submit(client, Guid.NewGuid(), bytes, Claims(alice)),
            HttpStatusCode.Forbidden, "local_pilot_only");
        client.DefaultRequestHeaders.Remove("Origin");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", alice.Token);
        var response = await Submit(client, Guid.NewGuid(), bytes, Claims(alice));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(alice.Token, await response.Content.ReadAsStringAsync(_token));
    }

    [Fact]
    public void RankedPilotRequiresAnImportedRelease()
    {
        using var server = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:StandingsDatabase", Path.Combine(_root.FullName, "test.sqlite"));
            builder.UseSetting(AccountsFlag, "true");
            builder.UseSetting(RankedFlag, "true");
        });
        var error = Assert.Throws<OptionsValidationException>(() => server.CreateClient());
        Assert.Contains("imported releases", error.Message);
    }

    [Fact]
    public void AnalysisAndRankedModesAreMutuallyExclusive()
    {
        using var server = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:StandingsDatabase", Path.Combine(_root.FullName, "test.sqlite"));
            builder.UseSetting(AccountsFlag, "true");
            builder.UseSetting(RankedFlag, "true");
            builder.UseSetting("Leaderboards:EnableReplayVerification", "true");
        });
        var error = Assert.Throws<OptionsValidationException>(() => server.CreateClient());
        Assert.Contains("analysis-only", error.Message);
    }
}
