using Microsoft.Extensions.Options;
using YARL.Catalog;

namespace YARL.Provider;

internal static class ProviderRegistration
{
    public static void AddProvider(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddOptions<ProviderMetadataOptions>()
            .Bind(configuration.GetSection(ProviderMetadataOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.DisplayName) &&
                           !string.IsNullOrWhiteSpace(options.ProviderType),
                "Provider metadata must include display name and provider type.")
            .Validate(options => options.ApiVersion == "v1", "This build only supports ApiVersion v1.")
            .Validate(options => options.Capabilities is not null, "Provider capabilities are required.")
            .Validate(options => options.Capabilities?.SupportsLeaderboardRead != true ||
                                 !string.IsNullOrWhiteSpace(configuration["Leaderboards:StandingsDatabase"]),
                "SupportsLeaderboardRead requires Leaderboards:StandingsDatabase.")
            .Validate(options => options.Capabilities?.SupportsAccounts != true ||
                                 !string.IsNullOrWhiteSpace(configuration["Leaderboards:StandingsDatabase"]),
                "SupportsAccounts requires Leaderboards:StandingsDatabase.")
            .Validate(options => options.Capabilities?.SupportsReplayUpload != true ||
                                 (environment.IsDevelopment() && options.Capabilities.SupportsAccounts &&
                                  !configuration.GetValue<bool>("Leaderboards:EnableReplayVerification")),
                "SupportsReplayUpload requires Development, SupportsAccounts and the analysis-only endpoint disabled.")
            .Validate<IOptions<OfficialSongCatalogOptions>>((options, catalog) =>
                    options.Capabilities?.SupportsReplayUpload != true ||
                    (catalog.Value.Songs.Count == 0 && catalog.Value.ReleaseDirectories.Length > 0),
                "SupportsReplayUpload requires imported releases only.")
            .Validate(options => options.Capabilities?.SupportsAccountRegistration != true ||
                                 options.Capabilities.SupportsAccounts,
                "SupportsAccountRegistration requires SupportsAccounts.")
            .ValidateOnStart();
    }
}
