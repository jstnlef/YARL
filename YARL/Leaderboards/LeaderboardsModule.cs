using YARL.Leaderboards.Configuration;
using YARL.Leaderboards.Endpoints;
using YARL.Leaderboards.Services;

namespace YARL.Leaderboards;

public static class LeaderboardsModule
{
    public static IServiceCollection AddLeaderboards(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ProviderMetadataOptions>()
            .Bind(configuration.GetSection(ProviderMetadataOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.DisplayName) &&
                           !string.IsNullOrWhiteSpace(options.ProviderType) &&
                           !string.IsNullOrWhiteSpace(options.ApiVersion),
                "Provider metadata must include display name, provider type, and API version.")
            .Validate(options => options.Capabilities is not null, "Provider capabilities are required.")
            .Validate(options => options.Capabilities?.SupportsCustomSongs != true,
                "SupportsCustomSongs cannot be enabled with the official-only catalog.")
            .Validate(options => options.Capabilities?.SupportsReplayUpload != true,
                "SupportsReplayUpload requires a public ranked submission endpoint. Private verification is analysis only.")
            .Validate(options => options.Capabilities?.SupportsAccountRegistration != true,
                "SupportsAccountRegistration cannot be enabled until account registration is available.")
            .ValidateOnStart();

        services.AddOptions<OfficialSongCatalogOptions>()
            .Bind(configuration.GetSection(OfficialSongCatalogOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IOfficialSongCatalog, InMemoryOfficialSongCatalog>();

        services.AddSingleton<ReplayVerifier>();

        return services;
    }

    public static IEndpointRouteBuilder MapLeaderboards(this IEndpointRouteBuilder endpoints)
    {
        var providerGroup = endpoints.MapGroup("/provider");
        GetProviderInfoEndpoint.Map(providerGroup);

        var songGroup = endpoints.MapGroup("/songs");
        GetSongStatusEndpoint.Map(songGroup);

        return endpoints;
    }
}
