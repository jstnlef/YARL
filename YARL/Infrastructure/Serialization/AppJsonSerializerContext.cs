using System.Text.Json.Serialization;
using YARL.Leaderboards.Contracts;

namespace YARL.Infrastructure.Serialization;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ApiEnvelope<ProviderInfoResponse>))]
[JsonSerializable(typeof(ApiEnvelope<SongStatusResponse>))]
[JsonSerializable(typeof(ApiEnvelope<ReplayVerification>))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal partial class AppJsonSerializerContext : JsonSerializerContext
{
}
