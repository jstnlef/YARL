using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using YARL.Accounts;
using YARL.Provider;
using YARL.Standings;

namespace YARL.Api;

internal sealed class Participant
{
    public required string AccountId { get; init; }
    public required string Token { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    AllowDuplicateProperties = false, RespectNullableAnnotations = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(Participant[]))]
internal partial class ParticipantJsonContext : JsonSerializerContext
{
}

internal union AuthenticationResult(SubmissionIdentity, SubmissionDecision, ProblemHttpResult);

internal sealed class SubmissionAuthentication(
    AccountStore accounts, StandingsStore standings, IOptions<ProviderMetadataOptions> provider)
{
    // Check retries before decoding the replay under today's version and catalog policy.
    // A new identity still requires slot-count verification, consent and live completion.
    public AuthenticationResult Check(Guid key, string ruleset, ReadOnlySpan<byte> replay, ReadOnlySpan<byte> participants)
    {
        if (key == Guid.Empty || string.IsNullOrWhiteSpace(ruleset) || replay.IsEmpty ||
            participants.Length is 0 or > 16 * 1024)
        {
            return ApiProblems.Error(400, "invalid_form");
        }

        Participant?[]? claims;
        try
        {
            claims = JsonSerializer.Deserialize(participants, ParticipantJsonContext.Default.ParticipantArray);
        }
        catch (JsonException)
        {
            return ApiProblems.Error(400, "invalid_form");
        }
        if (claims is not { Length: >= 1 and <= 32 } ||
            claims.Any(p => p != null && (string.IsNullOrWhiteSpace(p.AccountId) || string.IsNullOrWhiteSpace(p.Token))))
        {
            return ApiProblems.Error(400, "invalid_form");
        }

        var capabilities = provider.Value.Capabilities;
        var ids = claims.Select(p => p?.AccountId).ToArray();
        if (!capabilities.SupportsAccounts || (claims.Length > 1 && !capabilities.SupportsBand) ||
            !SubmissionIdentity.ValidRoster(ids))
        {
            return ApiProblems.Error(403, "invalid_claims");
        }

        var owners = accounts.SessionOwners(claims.Select(p => p?.Token).ToArray());
        var expired = new Dictionary<string, string[]>();
        for (var i = 0; i < claims.Length; i++)
        {
            if (claims[i] == null)
            {
                continue;
            }
            if (owners[i] == null)
            {
                expired[$"participants[{i}].token"] = ["session_expired"];
            }
            else if (owners[i] != ids[i])
            {
                return ApiProblems.Error(403, "invalid_claims");
            }
        }
        if (expired.Count > 0)
        {
            return ApiProblems.Error(401, "session_expired", expired);
        }

        var identity = new SubmissionIdentity(key, ruleset, replay, [.. ids]);
        try
        {
            if (standings.Find(identity) is { } previous)
            {
                return previous;
            }
            return identity;
        }
        catch (SubmissionConflictException)
        {
            return ApiProblems.Error(409, "idempotency_conflict");
        }
    }
}
