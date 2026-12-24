using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using YARL.Catalog;
using YARL.Provider;

namespace YARL.Api;

internal static class GetSongStatusEndpoint
{
    public static RouteHandlerBuilder Map(RouteGroupBuilder group) =>
        group.MapGet("/{songHash}/status", Handle)
            .WithName("GetSongStatus");

    private static Results<Ok<ApiEnvelope<SongStatusResponse>>, ValidationProblem> Handle(
        string songHash,
        SongCatalog catalog,
        IOptions<ProviderMetadataOptions> provider)
    {
        if (!SongHash.TryParse(songHash, out var parsedSongHash))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["songHash"] = ["Song hash must be a 40-character SHA-1 hex string."]
            });
        }

        var song = catalog.Describe(parsedSongHash);
        var capabilities = provider.Value.Capabilities;
        var reason = song switch
        {
            null => "not_in_official_catalog",
            _ when !capabilities.SupportsOfficialSongs => "official_songs_unsupported",
            _ when !capabilities.SupportsReplayUpload => "replay_upload_disabled",
            _ => null
        };

        var status = new SongStatusResponse(
            IsOfficial: song is not null,
            SourceFamily: song?.SourceFamily,
            SongEligible: song is not null && capabilities.SupportsOfficialSongs,
            SubmissionAllowed: reason is null,
            ReasonCode: reason,
            ProfileId: song?.ProfileId,
            ReleaseId: song?.ReleaseId,
            ReleaseTag: song?.ReleaseTag);

        return TypedResults.Ok(ApiEnvelope<SongStatusResponse>.Ok(status));
    }
}
