using YARL.Provider;

namespace YARL.Api;

public sealed record ProviderInfoResponse(
    string DisplayName,
    string ProviderType,
    string ApiVersion,
    ProviderCapabilities Capabilities,
    string Ruleset,
    int ReplayVersion,
    int EngineVersion);
