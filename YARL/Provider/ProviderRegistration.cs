namespace YARL.Provider;

internal static class ProviderRegistration
{
    public static void AddProvider(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ProviderMetadataOptions>()
            .Bind(configuration.GetSection(ProviderMetadataOptions.SectionName))
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.DisplayName) &&
                           !string.IsNullOrWhiteSpace(options.ProviderType),
                "Provider metadata must include display name and provider type.")
            .Validate(options => options.ApiVersion == "v1", "This build only supports ApiVersion v1.")
            .Validate(options => options.Capabilities is not null, "Provider capabilities are required.")
            .Validate(options => options.Capabilities?.SupportsLeaderboardRead != true,
                "SupportsLeaderboardRead requires published standings.")
            .Validate(options => options.Capabilities?.SupportsAccounts != true ||
                                 !string.IsNullOrWhiteSpace(configuration["Leaderboards:StandingsDatabase"]),
                "SupportsAccounts requires Leaderboards:StandingsDatabase.")
            .Validate(options => options.Capabilities?.SupportsReplayUpload != true,
                "SupportsReplayUpload requires a public ranked submission endpoint. Private verification is analysis only.")
            .Validate(options => options.Capabilities?.SupportsAccountRegistration != true ||
                                 options.Capabilities.SupportsAccounts,
                "SupportsAccountRegistration requires SupportsAccounts.")
            .ValidateOnStart();
    }
}
