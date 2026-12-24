using System.Text.Json.Serialization;
using YARL.Leaderboards.Contracts;
using YARL.Leaderboards.Catalog;

namespace YARL.Infrastructure.Serialization;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ApiEnvelope<ProviderInfoResponse>))]
[JsonSerializable(typeof(ApiEnvelope<SongStatusResponse>))]
[JsonSerializable(typeof(ApiEnvelope<ReplayVerification>))]
[JsonSerializable(typeof(LauncherProfile))]
[JsonSerializable(typeof(OfficialRelease))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}
