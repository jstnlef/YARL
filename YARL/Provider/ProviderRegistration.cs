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
            .Validate(options => options.Capabilities?.SupportsCustomSongs != true,
                "SupportsCustomSongs cannot be enabled with the official-only catalog.")
            .Validate(options => options.Capabilities?.SupportsReplayUpload != true,
                "SupportsReplayUpload requires a public ranked submission endpoint. Private verification is analysis only.")
            .Validate(options => options.Capabilities?.SupportsAccountRegistration != true,
                "SupportsAccountRegistration cannot be enabled until account registration is available.")
            .ValidateOnStart();
    }
}
