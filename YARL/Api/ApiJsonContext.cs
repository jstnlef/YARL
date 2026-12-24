using System.Text.Json.Serialization;
using YARL.Verification;

namespace YARL.Api;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(ApiEnvelope<ProviderInfoResponse>))]
[JsonSerializable(typeof(ApiEnvelope<SongStatusResponse>))]
[JsonSerializable(typeof(ApiEnvelope<ReplayVerification>))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
internal partial class ApiJsonContext : JsonSerializerContext
{
}
