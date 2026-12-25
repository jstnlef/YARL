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
            return ApiProblems.Invalid("songHash", "invalid_song_hash", "Song hash must be a 40-character SHA-1 hex string.");
        }

        var song = catalog.Describe(parsedSongHash);
        var reason = song switch
        {
            null => "not_in_official_catalog",
            _ when !provider.Value.Capabilities.SupportsReplayUpload => "replay_upload_disabled",
            _ => null
        };

        var status = new SongStatusResponse(
            SourceFamily: song?.SourceFamily,
            SongEligible: song is not null,
            SubmissionAllowed: reason is null,
            ReasonCode: reason,
            ProfileId: song?.ProfileId,
            ReleaseId: song?.ReleaseId,
            ReleaseTag: song?.ReleaseTag);

        return TypedResults.Ok(ApiEnvelope<SongStatusResponse>.Ok(status));
    }
}
