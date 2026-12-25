using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using YARG.Core;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARL.Accounts;
using YARL.Api;
using YARL.Catalog;
using YARL.Standings;
using YARL.Verification;
using static YARL.Tests.Api.SubmissionAuthenticationTests;

namespace YARL.Tests.Api;

public sealed class ReplayVerificationTests(TestApiFactory factory)
    : IClassFixture<TestApiFactory>, IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    public void Dispose() => _root.Delete(true);

    [Fact]
    public void DistinguishesRejectedInputFromMissingCatalogFiles()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 1, false);
        using var server = Configure(song.Hash.ToString());
        var verifier = server.Services.GetRequiredService<ReplayVerifier>();
        var path = Path.Combine(_root.FullName, "upload.replay");
        File.WriteAllBytes(path, []);
        Assert.Equal(RejectionReason.InvalidReplay, verifier.Verify(path).Value);

        File.WriteAllBytes(path, bytes);
        File.Delete(Path.Combine(_root.FullName, "notes.chart"));
        Assert.Equal(VerificationFailure.ChartUnavailable, verifier.Verify(path).Value);
    }

    [Fact]
    public void EmptyExpertPartKeepsVerifiedScoreAndPublicReasonOrder()
    {
        var song = CreateSong(Difficulty.Hard);
        var bytes = CreateReplay(song, 2, false, firstDifficulty: Difficulty.Hard, otherDifficulty: Difficulty.Hard);
        using var server = Configure(song.Hash.ToString());
        var verifier = server.Services.GetRequiredService<ReplayVerifier>();
        var path = Path.Combine(_root.FullName, "upload.replay");
        File.WriteAllBytes(path, bytes);
        var assessment = Assert.IsType<PerformanceAssessment>(verifier.Verify(path).Value);
        Assert.Equal(ReferenceFailure.EmptyPart, assessment.Reference.Value);
        var response = ReplayVerification.From(assessment);
        Assert.True(response.ScoreVerified);
        Assert.Null(response.CatalogManifestSha256);
        Assert.Null(response.ExpertReferenceScore);
        Assert.Null(response.NormalizedBandPercent);
        Assert.Equal("indeterminate", response.ReplayEligibility);
        Assert.Equal("indeterminate", response.Eligibility);
        Assert.Equal(["expert_reference_unavailable", "session_history_unavailable", "ownership_unverified"],
            response.Reasons);
    }

    [Fact]
    public async Task VerificationRequiresOptIn()
    {
        using var client = factory.CreateClient();
        using var response = await client.PostAsync("/submissions", null, _token);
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
        Assert.Equal(result.ReplayHeaderScore, result.CalculatedPlayerTotal);
        Assert.Equal(0, result.BandBonusScore);
        if (count == 1 || swapPoints) Assert.Null(result.NormalizedBandPercent);
        Assert.True(result.CalculatedBandScore > 0);
        Assert.Equal(!swapPoints, result.ScoreVerified);
        Assert.All(result.Players, player => Assert.Equal(!swapPoints, player.StatsMatch));
        Assert.Equal("official-default-v1", result.Ruleset);
        Assert.Equal(swapPoints ? "ineligible" : "eligible", result.ReplayEligibility);
        Assert.Equal(swapPoints ? "ineligible" : "indeterminate", result.Eligibility);
        Assert.Contains("session_history_unavailable", result.Reasons);
        Assert.Contains("ownership_unverified", result.Reasons);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task VerifiesSharedStarPowerAgainstLiveGameplay(bool swapBonuses, bool includeBonusInHeader)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 2, false, true, swapBonuses, includeBonusInHeader);
        using var server = Configure(song.Hash.ToString());
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<ApiEnvelope<ReplayVerification>>(_token))!.Data;

        Assert.Equal(200, _liveBonus);
        Assert.Equal(600, _liveScore);
        Assert.Equal(_liveBonus, result.BandBonusScore);
        Assert.Equal(_liveScore, result.CalculatedBandScore);
        if (result.ScoreVerified)
        {
            Assert.True(result.ExpertReferenceScore > 0);
            Assert.Equal(100d * _liveScore / result.ExpertReferenceScore, result.NormalizedBandPercent);
        }
        else Assert.Null(result.NormalizedBandPercent);
        Assert.Equal(_liveScore - _liveBonus, result.CalculatedPlayerTotal);
        Assert.Equal(!swapBonuses && !includeBonusInHeader, result.ScoreVerified);
        Assert.All(result.Players, player => Assert.Equal(!swapBonuses, player.StatsMatch));
        Assert.Equal(result.BandBonusScore, result.Players.Sum(p => (long)p.RecordedBandBonus));
    }

    [Fact]
    public async Task MixedDifficultyUsesSameExpertLineupIncludingDuplicateParts()
    {
        var song = CreateSong();
        using var server = Configure(song.Hash.ToString());
        using var client = server.CreateClient();

        async Task<ReplayVerification> Verify(Difficulty first)
        {
            using var response = await Upload(client, CreateReplay(song, 2, false, firstDifficulty: first));
            response.EnsureSuccessStatusCode();
            var result = (await response.Content.ReadFromJsonAsync<ApiEnvelope<ReplayVerification>>(_token))!.Data;
            Assert.True(result.ScoreVerified);
            Assert.True(result.ExpertReferenceScore > 0);
            return result;
        }

        var expert = await Verify(Difficulty.Expert);
        var mixed = await Verify(Difficulty.Easy);
        Assert.Equal(expert.ExpertReferenceScore, mixed.ExpertReferenceScore);
        Assert.True(mixed.NormalizedBandPercent < expert.NormalizedBandPercent);
    }

    [Theory]
    [InlineData(32, "not_in_official_catalog")]
    [InlineData(33, "invalid_replay")]
    public async Task EnforcesPlayerLimitBeforeCatalogLookup(int players, string error)
    {
        var bytes = CreateReplay(CreateSong(), players, false);
        using var server = Configure(TestApiFactory.UnknownSongHash);
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        await AssertProblem(response, HttpStatusCode.BadRequest, error);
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

        using var server = Configure(TestApiFactory.UnknownSongHash);
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        await AssertProblem(response, HttpStatusCode.BadRequest, error);
    }

    [Theory]
    [InlineData("invalid_replay")]
    [InlineData("not_in_official_catalog")]
    [InlineData("replay_only_required")]
    public async Task RejectsInvalidSubmissions(string error)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 1, false);
        if (error == "invalid_replay")
        {
            bytes[^1] ^= 1;
        }

        using var server = Configure(error == "not_in_official_catalog" ? TestApiFactory.UnknownSongHash : song.Hash.ToString());
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes, error == "replay_only_required");
        await AssertProblem(response, HttpStatusCode.BadRequest, error);
    }

    [Fact]
    public async Task KnownSongWithoutChartIsAProviderFailure()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 1, false);
        File.Delete(Path.Combine(_root.FullName, "notes.chart"));
        using var server = Configure(song.Hash.ToString());
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        await AssertProblem(response, HttpStatusCode.ServiceUnavailable, "chart_unavailable", retryable: true);
    }

    [Theory]
    [InlineData("Origin", "https://example.org", "local_analysis_only")]
    [InlineData("Authorization", "Bearer test", "replay_upload_disabled")]
    [InlineData("Idempotency-Key", "test", "replay_upload_disabled")]
    public async Task LocalAnalysisRefusesBrowserAndRankedRequests(string header, string value, string code)
    {
        using var server = Configure(TestApiFactory.KnownSongHash);
        using var client = server.CreateClient();
        client.DefaultRequestHeaders.Add(header, value);
        using var response = await Upload(client, [1]);
        await AssertProblem(response, HttpStatusCode.Forbidden, code);
    }

    [Fact]
    public async Task LocalAnalysisRejectsParticipantsEvenWithoutASubmissionKey()
    {
        using var server = Configure(TestApiFactory.KnownSongHash);
        using var client = server.CreateClient();
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent([1]), "replayFile", "test.replay");
        form.Add(JsonContent.Create(new[] { new { accountId = "alice", token = "test-session" } }), "participants");

        using var response = await client.PostAsync("/submissions", form, _token);
        await AssertProblem(response, HttpStatusCode.BadRequest, "replay_only_required");
        Assert.DoesNotContain("test-session", await response.Content.ReadAsStringAsync(_token));
    }

    [Fact]
    public async Task LocalAnalysisRequiresMultipartEvenForFormFields()
    {
        using var server = Configure(TestApiFactory.KnownSongHash);
        using var client = server.CreateClient();
        using var content = new FormUrlEncodedContent([new("reqType", "replayOnly")]);
        using var response = await client.PostAsync("/submissions", content, _token);
        await AssertProblem(response, HttpStatusCode.UnsupportedMediaType, "multipart_required");
    }

    private async Task AssertProblem(HttpResponseMessage response, HttpStatusCode status, string code, bool retryable = false)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(_token);
        Assert.Equal((int) status, problem.GetProperty("status").GetInt32());
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal(retryable, problem.GetProperty("retryable").GetBoolean());
        if (status == HttpStatusCode.BadRequest)
        {
            Assert.Equal(code, problem.GetProperty("errors").GetProperty("replayFile")[0].GetString());
        }
    }

    [Theory]
    [InlineData("three_pauses", null)]
    [InlineData("outside_window", null)]
    [InlineData("no_fail_off", null)]
    [InlineData("four_pauses", "excessive_pauses")]
    [InlineData("assisted", "replay_player")]
    [InlineData("speed", "nonstandard_speed")]
    [InlineData("frame_speed", "nonstandard_speed")]
    [InlineData("preset", "nondefault_preset")]
    [InlineData("parameters", "nondefault_parameters")]
    [InlineData("modifier", "modifiers")]
    [InlineData("early_save", "incomplete_part")]
    public async Task EvaluatesReplayRulesIndependentlyOfAccountOwnership(string scenario, string? violation)
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 2, false);
        var path = Path.Combine(_root.FullName, "original.replay");
        File.WriteAllBytes(path, bytes);
        var (_, info, data) = ReplayIO.TryDeserialize(path, default);
        var frame = data.Frames[1];
        var pauses = Array.Empty<PauseInfo>();
        switch (scenario)
        {
            case "three_pauses": pauses = [new(), new(), new()]; break;
            case "four_pauses": pauses = [new(), new(), new(), new() { PauseTime = 20 }]; break;
            case "outside_window": pauses = [new(), new(), new(), new() { PauseTime = 20.01 }]; break;
            case "no_fail_off": data = new ReplayData(new(), new(), new(), false, data.Frames, []); break;
            case "assisted": info.Stats[1] = new GuitarReplayStats(frame.Profile.Name, true, (GuitarStats)frame.Stats); break;
            case "frame_speed": frame.EngineParameters.SongSpeed = .9; break;
            case "preset": frame.Profile.EnginePreset = EnginePreset.Casual.Id; break;
            case "parameters": frame.EngineParameters.StarMultiplierThresholds[0] += .01f; break;
            case "modifier": frame.Profile.AddSingleModifier(Modifier.AllStrums); break;
        }
        var (ok, saved) = ReplayIO.TrySerialize(_root.FullName, song, scenario == "speed" ? .9f : 1,
            scenario == "early_save" ? 2 : 25, info.BandScore, default, pauses, false, info.Stats, data);
        Assert.True(ok);
        using var server = Configure(song.Hash.ToString());
        using var client = server.CreateClient();
        using var response = await Upload(client, File.ReadAllBytes(saved.FilePath));
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<ApiEnvelope<ReplayVerification>>(_token))!.Data;
        if (violation is null)
        {
            Assert.Equal("eligible", result.ReplayEligibility);
            Assert.Equal("indeterminate", result.Eligibility);
        }
        else
        {
            Assert.Contains(violation, result.Reasons);
            Assert.Equal("ineligible", result.ReplayEligibility);
            Assert.Null(result.NormalizedBandPercent);
        }
    }

    private string WriteProfile(string title = "Test")
    {
        var file = Path.Combine(_root.FullName, "launcher.json");
        File.WriteAllText(file, $$$"""
            {
              "uuid":"389c79a2-e69b-420c-b122-6ed365a76c7d", "type":"setlist",
              "metadata":{"name":"Fixture","songs":[{"title":"{{{title}}}","artist":"Test Artist"}]},
              "version":{"type":"embedded","version":{"uuid":"af35396a-9f37-4906-963f-662270a609fa","tag":"test-v1"}}
            }
            """);
        return file;
    }

    [Fact]
    public async Task ImportedReleaseSuppliesSongStatusAndReplayChartWithoutAudio()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 2, false, true);
        var output = Path.Combine(_root.FullName, "release");
        var release = OfficialRelease.Import(WriteProfile(), "yarn", _root.FullName, output);
        var entry = Assert.Single(release.Songs);
        Assert.Equal(song.Hash.ToString().ToLowerInvariant(), entry.SongHash);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(output, entry.SongHash)).Length);
        File.Delete(Path.Combine(_root.FullName, "notes.chart"));
        using var server = Activate(output);
        using var client = server.CreateClient();
        var provider = await client.GetFromJsonAsync<ApiEnvelope<ProviderInfoResponse>>("/provider/info", _token);
        Assert.False(provider!.Data.Capabilities.SupportsReplayUpload);
        var status = await client.GetFromJsonAsync<ApiEnvelope<SongStatusResponse>>($"/songs/{entry.SongHash}/status", _token);
        Assert.True(status!.Data.SongEligible);
        Assert.False(status.Data.SubmissionAllowed);
        Assert.Equal("replay_upload_disabled", status.Data.ReasonCode);
        Assert.Equal("yarn", status.Data.SourceFamily);
        Assert.Equal(release.ProfileId, status.Data.ProfileId);
        Assert.Equal(release.ReleaseId, status.Data.ReleaseId);
        Assert.Equal(release.Tag, status.Data.ReleaseTag);
        using var response = await Upload(client, bytes);
        response.EnsureSuccessStatusCode();
        var result = (await response.Content.ReadFromJsonAsync<ApiEnvelope<ReplayVerification>>(_token))!.Data;
        Assert.True(result.ScoreVerified);
        Assert.Equal(entry.SongHash, result.SongHash);
        Assert.Equal(ManifestDigest(output), result.CatalogManifestSha256);
        Assert.Equal(provider.Data.Ruleset, result.Ruleset);
        Assert.Equal(provider.Data.ReplayVersion, result.ReplayVersion);
        Assert.Equal(provider.Data.EngineVersion, result.EngineVersion);
        Assert.Equal(provider.Data.EngineVersion, result.ValidatorEngineVersion);
        Assert.Equal(typeof(ReplayVerifier).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
            result.ValidatorBuild);
        Assert.Equal(typeof(ReplayIO).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
            result.CoreBuild);

        File.AppendAllText(Path.Combine(output, entry.SongHash, "song.ini"), "hopo_frequency = 11");
        using var changed = await Upload(client, bytes);
        await AssertProblem(changed, HttpStatusCode.ServiceUnavailable, "chart_unavailable", retryable: true);
    }

    [Fact]
    public async Task LocalAnalysisNeverCreditsAnAttemptEvenWithStandingsConfigured()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 2, false);
        var path = Path.Combine(_root.FullName, "attempt.replay");
        File.WriteAllBytes(path, bytes);
        var output = Path.Combine(_root.FullName, "release");
        OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, output);
        var database = Path.Combine(_root.FullName, "standings.sqlite");
        using var original = Activate(output);
        using var server = original.WithWebHostBuilder(builder =>
            builder.UseSetting("Leaderboards:StandingsDatabase", database));
        using var client = server.CreateClient();
        using var response = await Upload(client, bytes);
        response.EnsureSuccessStatusCode();
        var store = server.Services.GetRequiredService<StandingsStore>();
        var assessment = Verify(server, path);
        var board = Board.From(assessment);
        Assert.Empty(store.ReadBoard(board).Entries);

        var request = new SubmissionIdentity(Guid.NewGuid(), board.Ruleset, bytes, "Alice", null);
        store.Record(request, assessment);
        var entry = Assert.Single(new StandingsStore(database).ReadBoard(board).Entries);
        Assert.Equal(assessment.CalculatedBandScore, entry.Score);
        Assert.Equal(assessment.ExpertReferenceScore, entry.ExpertReferenceScore);
    }

    [Fact]
    public void RetryingARecordedBandRequiresFreshSessionsForTheSameSlots()
    {
        var song = CreateSong();
        var bytes = CreateReplay(song, 3, false);
        var path = Path.Combine(_root.FullName, "attempt.replay");
        File.WriteAllBytes(path, bytes);
        var output = Path.Combine(_root.FullName, "release");
        OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, output);
        using var original = Activate(output);
        using var server = original.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:StandingsDatabase", Path.Combine(_root.FullName, "standings.sqlite"));
            builder.UseSetting("Leaderboards:Provider:Capabilities:SupportsAccounts", "true");
        });
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var store = server.Services.GetRequiredService<StandingsStore>();
        var password = Guid.NewGuid().ToString();
        var alice = accounts.Register("Alice", password)!;
        var bob = accounts.Register("Bob", password)!;
        var key = Guid.NewGuid();
        var assessment = Verify(server, path);
        var ruleset = assessment.Validator.Ruleset;

        var shortRoster = auth.Check(key, ruleset, bytes, Claims(alice, bob));
        var incomplete = Assert.IsType<SubmissionIdentity>(shortRoster.Value);
        Assert.Throws<ArgumentException>(() => store.Record(incomplete, assessment));
        Assert.Null(store.Find(incomplete));

        var initial = auth.Check(key, ruleset, bytes, Claims(alice, null, bob));
        var identity = Assert.IsType<SubmissionIdentity>(initial.Value);
        var receipt = store.Record(identity, assessment);
        Assert.Equal(identity.Accounts, receipt.Standing!.Slots.Select(s => s.AccountId));

        Assert.True(accounts.Logout(bob.Token));
        Problem(auth.Check(key, ruleset, bytes, Claims(alice, null, bob)), 401, "session_expired");
        var renewed = accounts.Login("Bob", password)!;
        var retry = auth.Check(key, ruleset, bytes, Claims(alice, null, renewed));
        Assert.Equal(receipt.SubmissionId, Assert.IsType<SubmissionDecision>(retry.Value).SubmissionId);
        Problem(auth.Check(key, ruleset, bytes, Claims(alice, renewed, null)), 409, "idempotency_conflict");
        Problem(auth.Check(key, ruleset, bytes, Claims(alice, null, null)), 409, "idempotency_conflict");
        Problem(auth.Check(key, ruleset, [1], Claims(alice, null, renewed)), 409, "idempotency_conflict");
        Assert.Single(store.ReadBoard(Board.From(assessment)).Entries);
    }

    [Fact]
    public void ManifestDigestIsPinnedAtActivationAndIndependentOfScoring()
    {
        var song = CreateSong();
        var path = Path.Combine(_root.FullName, "attempt.replay");
        File.WriteAllBytes(path, CreateReplay(song, 1, false));
        var output = Path.Combine(_root.FullName, "release");
        OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, output);
        using var original = Activate(output);
        var first = Verify(original, path);

        File.AppendAllText(Path.Combine(output, "catalog.json"), "\n");
        using var updated = Activate(output);
        var second = Verify(updated, path);

        Assert.Equal(first.CatalogManifestSha256, Verify(original, path).CatalogManifestSha256);
        Assert.Equal(ManifestDigest(output), second.CatalogManifestSha256);
        Assert.NotEqual(first.CatalogManifestSha256, second.CatalogManifestSha256);
        Assert.Equal(first.SongHash, second.SongHash);
        Assert.True(first.ScoreVerified && second.ScoreVerified);
        Assert.Equal(first.CalculatedPlayerTotal, second.CalculatedPlayerTotal);
    }

    [Fact]
    public void IniOnlyRevisionChangesScoringAndRollbackRestoresOriginalEvidence()
    {
        var song = CreateSong(sustainTicks: 48);
        var path = Path.Combine(_root.FullName, "attempt.replay");
        File.WriteAllBytes(path, CreateReplay(song, 1, false));
        var profile = WriteProfile();
        var active = Path.Combine(_root.FullName, "active");
        var previous = Path.Combine(_root.FullName, "previous");
        var source = _root.CreateSubdirectory("source").FullName;
        foreach (var name in new[] { "song.ini", "notes.chart" })
        {
            File.Move(Path.Combine(_root.FullName, name), Path.Combine(source, name));
        }

        var before = OfficialRelease.Import(profile, "yarg", source, active);
        using var original = Activate(active);
        var first = Verify(original, path);
        Assert.True(first.ScoreVerified);
        Assert.Equal(ManifestDigest(active), first.CatalogManifestSha256);

        // Reuse even the launcher IDs. Only the parser input changes.
        Directory.Move(active, previous);
        File.AppendAllText(Path.Combine(source, "song.ini"), "sustain_cutoff_threshold = 96\n");
        var after = OfficialRelease.Import(profile, "yarg", source, active);
        using var updated = Activate(active);
        var second = Verify(updated, path);
        Assert.Equal(first.SongHash, second.SongHash);
        Assert.Equal(before.ReleaseId, after.ReleaseId);
        Assert.Equal(before.Songs.Single().ChartSha256, after.Songs.Single().ChartSha256);
        Assert.NotEqual(before.Songs.Single().IniSha256, after.Songs.Single().IniSha256);
        Assert.Equal(ManifestDigest(active), second.CatalogManifestSha256);
        Assert.NotEqual(first.CatalogManifestSha256, second.CatalogManifestSha256);
        Assert.True(second.CalculatedPlayerTotal < first.CalculatedPlayerTotal);
        Assert.False(second.ScoreVerified);

        // An already-open host cannot silently switch to the replacement files.
        Assert.Equal(VerificationFailure.ChartUnavailable,
            original.Services.GetRequiredService<ReplayVerifier>().Verify(path).Value);
        Assert.Equal(ManifestDigest(previous), ReplayVerification.From(first).CatalogManifestSha256);

        Directory.Move(active, Path.Combine(_root.FullName, "updated"));
        Directory.Move(previous, active);
        using var rollback = Activate(active);
        var restored = Verify(rollback, path);
        Assert.True(restored.ScoreVerified);
        Assert.Equal(first.CatalogManifestSha256, restored.CatalogManifestSha256);
        Assert.Equal(first.CalculatedPlayerTotal, restored.CalculatedPlayerTotal);
    }

    private static PerformanceAssessment Verify(WebApplicationFactory<Program> server, string path) =>
        Assert.IsType<PerformanceAssessment>(server.Services.GetRequiredService<ReplayVerifier>().Verify(path).Value);

    private static string ManifestDigest(string directory) =>
        Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(directory, "catalog.json"))));

    private WebApplicationFactory<Program> Activate(string output) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Leaderboards:EnableReplayVerification", "true");
            builder.ConfigureServices(services => services.PostConfigure<OfficialSongCatalogOptions>(options =>
            {
                options.Songs.Clear();
                options.ReleaseDirectories = [output];
            }));
        });

    [Fact]
    public void ImportRejectsUnexpectedSongsAndNeverOverwritesARelease()
    {
        CreateSong();
        var output = Path.Combine(_root.FullName, "release");
        Assert.Throws<InvalidDataException>(() => OfficialRelease.Import(WriteProfile("Other"), "yarg", _root.FullName, output));
        Assert.False(Directory.Exists(output));
        OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, output);
        Assert.Throws<IOException>(() => OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, output));
        Assert.Single(OfficialRelease.Open(output).Entries);
    }

    [Theory]
    [InlineData("song.ini")]
    [InlineData("notes.chart")]
    [InlineData("profile.json")]
    public void ReleaseValidationRejectsChangedFiles(string name)
    {
        CreateSong();
        var output = Path.Combine(_root.FullName, "release");
        var release = OfficialRelease.Import(WriteProfile(), "yarg", _root.FullName, output);
        var folder = name == "profile.json" ? output : Path.Combine(output, release.Songs.Single().SongHash);
        File.AppendAllText(Path.Combine(folder, name), " ");
        Assert.Throws<InvalidDataException>(() => OfficialRelease.Open(output));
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
        return await client.PostAsync("/submissions", form, _token);
    }

    private SongEntry CreateSong(Difficulty difficulty = Difficulty.Expert, int sustainTicks = 0)
    {
        var directory = _root.FullName;
        File.WriteAllText(Path.Combine(directory, "song.ini"), "[song]\nname = Test\nartist = Test Artist\nsong_length = 5000\n");
        File.WriteAllBytes(Path.Combine(directory, "song.ogg"), []);
        File.WriteAllText(Path.Combine(directory, "notes.chart"), $$"""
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
            [EasySingle]
            {
              384 = N 0 0
            }
            [{{difficulty}}Single]
            {
              384 = S 2 96
              384 = N 0 {{sustainTicks}}
              768 = S 2 96
              768 = N 0 0
              1152 = N 0 0
            }
            """);
        return CacheHandler.RunScan(false, Path.Combine(directory, "cache.bin"),
            Path.Combine(directory, "bad.txt"), false, [directory]).Entries.Single().Value.Single();
    }

    private long _liveScore;
    private long _liveBonus;

    private byte[] CreateReplay(SongEntry song, int count, bool swapPoints, bool activate = false,
        bool swapBonuses = false, bool includeBonusInHeader = false, Difficulty firstDifficulty = Difficulty.Expert,
        Difficulty otherDifficulty = Difficulty.Expert)
    {
        var manager = new EngineManager();
        var chart = song.LoadChart()!;
        GameInput[] inputs =
        [
            GameInput.Create(.95, GuitarAction.Fret1, true),
            GameInput.Create(1, GuitarAction.StrumDown, true),
            GameInput.Create(1.05, GuitarAction.StrumDown, false),
            GameInput.Create(2, GuitarAction.StrumDown, true),
            GameInput.Create(2.05, GuitarAction.StrumDown, false),
            GameInput.Create(2.25, GuitarAction.StarPower, activate),
            GameInput.Create(3, GuitarAction.StrumDown, true)
        ];
        var frames = new ReplayFrame[count];
        for (var i = 0; i < count; i++)
        {
            var profile = new YargProfile
            {
                Name = $"Guest {i}", CurrentInstrument = Instrument.FiveFretGuitar,
                CurrentDifficulty = i == 0 ? firstDifficulty : otherDifficulty, EnginePreset = EnginePreset.Default.Id
            };
            var parameters = EnginePreset.Default.FiveFretGuitar.Create(
                [.06f,.12f,.2f,.47f,.78f,1.15f], [.05f,.1f,.2f,.35f,.65f,.95f], false);
            var notes = chart.FiveFretGuitar.GetDifficulty(profile.CurrentDifficulty).Clone();
            var engine = new YargFiveFretGuitarEngine(notes, chart.SyncTrack, parameters, false);
            engine.SetSpeed(1);
            manager.Register(engine, notes, chart, RockMeterPreset.Normal);
            frames[i] = new ReplayFrame(profile, parameters, engine.BaseStats, inputs);
        }

        // Generate the recording with the gameplay update loop, independently of ReplayAnalyzer.
        manager.InitializeHappiness(true);
        var next = 0;
        for (var tick = -120; tick <= 5 * 120; tick++)
        {
            var time = tick / 120d;
            while (next < inputs.Length && inputs[next].Time <= time)
            {
                foreach (var slot in manager.Engines)
                {
                    var input = inputs[next];
                    slot.BaseEngine.QueueInput(ref input);
                }
                next++;
            }
            manager.UpdateEngines(time);
        }

        _liveBonus = frames.Sum(f => (long)f.Stats.BandBonusScore);
        _liveScore = frames.Sum(f => (long)f.Stats.TotalScore) + _liveBonus;
        var data = new ReplayData(new(), new(), new(), true, frames, []);
        var summaries = new ReplayStats[count];
        for (var i = 0; i < count; i++)
        {
            var frame = frames[i];
            var stats = (GuitarStats)frame.Stats;
            if (swapBonuses) stats.BandBonusScore += i == 0 ? 1 : -1;
            var summary = new GuitarStats(stats);
            if (swapPoints) summary.CommittedScore += i == 0 ? 1 : -1;
            summaries[i] = new GuitarReplayStats(frame.Profile.Name, false, summary);
        }
        var (success, saved) = ReplayIO.TrySerialize(_root.FullName, song, 1, 5,
            summaries.Sum(s => s.Score) + (includeBonusInHeader ? (int)_liveBonus : 0), default, [], false, summaries, data);
        Assert.True(success);
        return File.ReadAllBytes(saved.FilePath);
    }
}
