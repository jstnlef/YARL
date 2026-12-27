using System.Text.Json;
using YARL.Api;
using YARL.Experiments;

namespace YARL.Tests.Api;

public sealed class ProviderContractTests
{
    [Fact]
    public void OnePerformanceCanEarnRawBandPointsAndIndependentSoloResults()
    {
        const string hash = TestApiFactory.KnownSongHash;
        var alice = new SlotResponse("FiveFretGuitar", "FiveFretGuitar", "Expert", null, new("a", "Alice"));
        var bob = alice with { Account = new("b", "Bob") };
        var response = ApiEnvelope<SubmissionResponse>.Ok(new("attempt", hash,
        [
            new(null, "credited")
            {
                PersonalBest = true,
                Standing = new("band", hash, 2, 2500, null, [alice, bob], ReplayUrl: "file/replay/band.replay")
            },
            new(1, "credited")
            {
                PersonalBest = false,
                Standing = new("earlier", hash, 7, 1800, null, [bob], EnginePreset: "Precision")
            },
            new(0, "rejected") { Reasons = ["unsupported_preset"] }
        ]));

        var type = ApiJsonContext.Default.ApiEnvelopeSubmissionResponse;
        var json = JsonSerializer.SerializeToElement(response, type);
        using var contract = new ProviderContract(hash);
        contract.ValidateDecision(json.GetProperty("data"));
        var results = json.GetProperty("data").GetProperty("results");
        Assert.Equal(JsonValueKind.Null, results[0].GetProperty("slot").ValueKind);
        Assert.False(results[0].GetProperty("standing").TryGetProperty("expertReferenceScore", out _));
        Assert.False(results[2].TryGetProperty("standing", out _));

        var decoded = json.Deserialize(type)!.Data.Results;
        Assert.Equal([null, 1, 0], decoded.Select(r => r.Slot));
        Assert.Equal(2500, decoded[0].Standing!.Score);
        Assert.Equal("Precision", decoded[1].Standing!.EnginePreset);
        Assert.False(decoded[1].PersonalBest);
        Assert.Equal("b", decoded[1].Standing!.Slots.Single().Account!.AccountId);
        Assert.Equal("unsupported_preset", Assert.Single(decoded[2].Reasons!));

        using var request = ReplayRequest.Create(decoded[0].Standing!.ReplayUrl);
        Assert.NotNull(request);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Null(request.Headers.Authorization);
        Assert.Equal("https://example.org/api/file/replay/band.replay",
            new Uri(new Uri("https://example.org/api/"), request.RequestUri!).AbsoluteUri);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("https://other.example/replay")]
    [InlineData("//other.example/replay")]
    [InlineData("/outside")]
    [InlineData("files/../outside")]
    [InlineData("files/%2e%2e/outside")]
    [InlineData(@"files\outside")]
    [InlineData("replay?key=1")]
    public void ReplayDownloadsRequireProviderRelativePaths(string? path)
    {
        Assert.Null(ReplayRequest.Create(path));
    }
}
