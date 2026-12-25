using System.Text.Json.Serialization;
using YARL.Accounts;

namespace YARL.Api;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Credentials))]
[JsonSerializable(typeof(ProfileUpdate))]
[JsonSerializable(typeof(ApiEnvelope<Account>))]
[JsonSerializable(typeof(ApiEnvelope<Session>))]
[JsonSerializable(typeof(ApiEnvelope<ProviderInfoResponse>))]
[JsonSerializable(typeof(ApiEnvelope<SongStatusResponse>))]
[JsonSerializable(typeof(ApiEnvelope<ReplayVerification>))]
[JsonSerializable(typeof(ApiEnvelope<SubmissionResponse>))]
[JsonSerializable(typeof(ApiEnvelope<StandingsResponse>))]
[JsonSerializable(typeof(CursorPosition))]
[JsonSerializable(typeof(Dictionary<string, string[]>))]
[JsonSerializable(typeof(HttpValidationProblemDetails))]
[JsonSerializable(typeof(Microsoft.AspNetCore.Mvc.ProblemDetails))]
internal partial class ApiJsonContext : JsonSerializerContext
{
}
