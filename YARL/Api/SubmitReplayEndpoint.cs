using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using YARL.Verification;

namespace YARL.Api;

internal static class SubmitReplayEndpoint
{
    private const int MaxBytes = ReplayVerifier.MaxReplayBytes;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/submissions", Handle)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 65536));

    private static async Task<IResult> Handle(HttpRequest request, ReplayVerifier verifier, CancellationToken token)
    {
        if ((request.HttpContext.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip)) ||
            request.Headers.ContainsKey("Origin"))
        {
            return ApiProblems.Error(403, "local_analysis_only");
        }
        // Never mistake an authenticated request for credit for a local analysis.
        if (request.Headers.ContainsKey("Authorization") || request.Headers.ContainsKey("Idempotency-Key"))
        {
            return ApiProblems.Error(403, "replay_upload_disabled");
        }
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) ||
            !contentType.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return ApiProblems.Error(415, "multipart_required");
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(token);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return ApiProblems.Error(413, "replay_too_large");
        }
        catch (InvalidDataException)
        {
            return ApiProblems.Invalid("replayFile", "invalid_form");
        }
        if (form.Files.Count != 1 || form.Files["replayFile"] is not { } file ||
            file.Length == 0 || form.Keys.Any(key => key != "reqType") ||
            (form.ContainsKey("reqType") && form["reqType"] != "replayOnly"))
        {
            return ApiProblems.Invalid("replayFile", "replay_only_required");
        }
        if (file.Length > MaxBytes)
        {
            return ApiProblems.Error(413, "replay_too_large");
        }

        var path = Path.GetTempFileName();
        try
        {
            await using (var stream = File.OpenWrite(path))
            {
                await file.CopyToAsync(stream, token);
            }

            return verifier.Verify(path) switch
            {
                PerformanceAssessment assessment =>
                    TypedResults.Ok(ApiEnvelope<ReplayVerification>.Ok(ReplayVerification.From(assessment))),
                RejectionReason reason => ApiProblems.Invalid("replayFile", Code(reason)),
                VerificationFailure failure => Failure(failure)
            };
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string Code(RejectionReason value) => value switch
    {
        RejectionReason.UnsupportedEngineVersion => "unsupported_engine_version",
        RejectionReason.UnsupportedReplayVersion => "unsupported_replay_version",
        RejectionReason.InvalidReplay => "invalid_replay",
        RejectionReason.SongNotInCatalog => "not_in_official_catalog",
        RejectionReason.InvalidSpeed => "invalid_speed",
        RejectionReason.InvalidInputs => "invalid_inputs",
        RejectionReason.InvalidPause => "invalid_pause",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static IResult Failure(VerificationFailure value) => value switch
    {
        VerificationFailure.ChartUnavailable => ApiProblems.Error(503, "chart_unavailable", retryable: true),
        VerificationFailure.SimulationFailed => ApiProblems.Error(500, "simulation_failed"),
        VerificationFailure.IncompleteSimulation => ApiProblems.Error(500, "incomplete_simulation"),
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}
