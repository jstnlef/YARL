using System.Text.Json.Serialization;
using YARL.Provider;

namespace YARL.Api;

public sealed record ProviderInfoResponse(
    string DisplayName,
    string ProviderType,
    string ApiVersion,
    ProviderCapabilities Capabilities,
    int ReplayVersion,
    int EngineVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string[]? EnginePresets = null)
{
    internal const string PilotPreset = nameof(YARG.Core.Game.EnginePreset.Default);
}
