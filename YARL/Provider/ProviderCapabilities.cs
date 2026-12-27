namespace YARL.Provider;

public sealed class ProviderCapabilities
{
    public bool SupportsBand { get; set; } = true;

    public bool SupportsLeaderboardRead { get; set; }

    public bool SupportsAccounts { get; set; }

    public bool SupportsReplayUpload { get; set; }

    public bool SupportsReplayPublishing => SupportsLeaderboardRead && SupportsReplayUpload;

    public bool SupportsAccountRegistration { get; set; }
}
