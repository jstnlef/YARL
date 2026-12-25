using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using YARL.Api;
using YARL.Provider;

namespace YARL.Tests.Api;

public class LeaderboardEndpointsTests(TestApiFactory factory) : IClassFixture<TestApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetProviderInfo_ReturnsExpectedMetadataEnvelope()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/provider/info", cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ApiEnvelope<ProviderInfoResponse>>(cancellationToken: cancellationToken);
        Assert.NotNull(payload);
        Assert.True(payload.Success);
        Assert.Equal("Test Official Provider", payload.Data.DisplayName);
        Assert.Equal("official", payload.Data.ProviderType);
        Assert.Equal("v1", payload.Data.ApiVersion);
        Assert.Equal("official-default-v1", payload.Data.Ruleset);
        Assert.Equal(22, payload.Data.ReplayVersion);
        Assert.Equal(10, payload.Data.EngineVersion);
        Assert.True(payload.Data.Capabilities.SupportsOfficialSongs);
        Assert.False(payload.Data.Capabilities.SupportsCustomSongs);
        Assert.True(payload.Data.Capabilities.SupportsBand);
        Assert.False(payload.Data.Capabilities.SupportsReplayUpload);
        Assert.False(payload.Data.Capabilities.SupportsAccountRegistration);
    }

    [Theory]
    [InlineData("v2")]
    [InlineData("")]
    public void Startup_RejectsUnsupportedApiVersion(string version)
    {
        using var server = factory.WithWebHostBuilder(builder =>
            builder.UseSetting($"{ProviderMetadataOptions.SectionName}:ApiVersion", version));

        var error = Assert.Throws<OptionsValidationException>(() => server.CreateClient());
        Assert.Contains("ApiVersion", error.Message);
    }

    [Theory]
    [InlineData(nameof(ProviderCapabilities.SupportsCustomSongs))]
    [InlineData(nameof(ProviderCapabilities.SupportsReplayUpload))]
    [InlineData(nameof(ProviderCapabilities.SupportsAccountRegistration))]
    public void Startup_RejectsUnavailableCapability(string capability)
    {
        using var server = factory.WithWebHostBuilder(builder =>
            builder.UseSetting($"{ProviderMetadataOptions.SectionName}:Capabilities:{capability}", "true"));

        var error = Assert.Throws<OptionsValidationException>(() => server.CreateClient());
        Assert.Contains(capability, error.Message);
    }

    [Theory]
    [InlineData(true, "replay_upload_disabled")]
    [InlineData(false, "official_songs_unsupported")]
    public async Task GetSongStatus_SeparatesCatalogMembershipFromSubmission(
        bool supportsOfficial, string reason)
    {
        using var server = factory.WithWebHostBuilder(builder =>
            builder.UseSetting($"{ProviderMetadataOptions.SectionName}:Capabilities:SupportsOfficialSongs",
                supportsOfficial.ToString()));
        using var client = server.CreateClient();
        var token = TestContext.Current.CancellationToken;
        async Task<ApiEnvelope<SongStatusResponse>> GetStatus(string hash)
        {
            using var response = await client.GetAsync($"/songs/{hash}/status", token);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var payload = await response.Content.ReadFromJsonAsync<ApiEnvelope<SongStatusResponse>>(cancellationToken: token);
            Assert.NotNull(payload);
            Assert.True(payload.Success);
            return payload;
        }

        var provider = await client.GetFromJsonAsync<ApiEnvelope<ProviderInfoResponse>>("/provider/info", token);
        Assert.Equal(supportsOfficial, provider!.Data.Capabilities.SupportsOfficialSongs);
        var known = await GetStatus(TestApiFactory.KnownSongHash);

        Assert.True(known.Data.IsOfficial);
        Assert.Equal("yarg", known.Data.SourceFamily);
        Assert.Equal(supportsOfficial, known.Data.SongEligible);
        Assert.False(known.Data.SubmissionAllowed);
        Assert.Equal(reason, known.Data.ReasonCode);

        var unknown = await GetStatus(TestApiFactory.UnknownSongHash);
        Assert.Null(unknown.Data.ProfileId);
        Assert.Null(unknown.Data.ReleaseId);
        Assert.Null(unknown.Data.ReleaseTag);
        Assert.False(unknown.Data.IsOfficial);
        Assert.Null(unknown.Data.SourceFamily);
        Assert.False(unknown.Data.SongEligible);
        Assert.False(unknown.Data.SubmissionAllowed);
        Assert.Equal("not_in_official_catalog", unknown.Data.ReasonCode);
    }

    [Fact]
    public async Task GetSongStatus_ForMalformedHash_ReturnsValidationProblem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var response = await _client.GetAsync("/songs/not-a-sha1/status", cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var payload = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(cancellationToken: cancellationToken);

        Assert.NotNull(payload);
        Assert.Contains("songHash", payload.Errors.Keys);
    }
}
