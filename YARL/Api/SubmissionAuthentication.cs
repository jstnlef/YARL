using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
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

internal sealed record AuthenticatedRoster(ImmutableArray<string?> Accounts);
internal sealed record ExpiredSessions(int[] Slots);
internal enum ClaimError { InvalidForm, InvalidClaims }
internal union AuthenticationResult(AuthenticatedRoster, ExpiredSessions, ClaimError);

internal sealed class SubmissionAuthentication(AccountStore accounts, IOptions<ProviderMetadataOptions> provider)
{
    internal const int MaxBytes = 16 * 1024;

    public AuthenticationResult Check(ReadOnlySpan<byte> participants)
    {
        if (participants.Length is 0 or > MaxBytes)
        {
            return ClaimError.InvalidForm;
        }

        Participant?[]? claims;
        try
        {
            claims = JsonSerializer.Deserialize(participants, ParticipantJsonContext.Default.ParticipantArray);
        }
        catch (JsonException)
        {
            return ClaimError.InvalidForm;
        }
        if (claims is not { Length: >= 1 and <= 32 } ||
            claims.Any(p => p != null && (string.IsNullOrWhiteSpace(p.AccountId) || string.IsNullOrWhiteSpace(p.Token))))
        {
            return ClaimError.InvalidForm;
        }

        var capabilities = provider.Value.Capabilities;
        var ids = claims.Select(p => p?.AccountId).ToImmutableArray();
        if (!capabilities.SupportsAccounts || (claims.Length > 1 && !capabilities.SupportsBand) ||
            !SubmissionIdentity.ValidRoster(ids))
        {
            return ClaimError.InvalidClaims;
        }

        var owners = accounts.SessionOwners(claims.Select(p => p?.Token).ToArray());
        var expired = new List<int>();
        for (var i = 0; i < claims.Length; i++)
        {
            if (claims[i] == null)
            {
                continue;
            }
            if (owners[i] == null)
            {
                expired.Add(i);
            }
            else if (owners[i] != ids[i])
            {
                return ClaimError.InvalidClaims;
            }
        }
        if (expired.Count > 0)
        {
            return new ExpiredSessions([.. expired]);
        }

        return new AuthenticatedRoster(ids);
    }
}
