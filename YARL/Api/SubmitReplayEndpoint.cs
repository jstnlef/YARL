using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using YARG.Core.Replays;
using YARL.Verification;

namespace YARL.Api;

internal static class SubmitReplayEndpoint
{
    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/submissions", Handle)
            .WithMetadata(new RequestSizeLimitAttribute(SubmissionFiles.MaxRequestBytes));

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
            return ApiProblems.Error(413, "submission_too_large");
        }
        catch (InvalidDataException)
        {
            return ApiProblems.Invalid("replayFile", "invalid_form");
        }
        if (form.Files.Count != 2 || form.Files["replayFile"] is not { Length: > 0 } replay ||
            form.Files["scoringChart"] is not { Length: > 0 } chart || form.Keys.Count != 0)
        {
            return ApiProblems.Invalid("replayFile", "invalid_form");
        }
        if (replay.Length > ReplayVerifier.MaxReplayBytes)
        {
            return ApiProblems.Error(413, "replay_too_large");
        }
        if (chart.Length > ScoringChartIO.MaxBytes)
        {
            return ApiProblems.Error(413, "scoring_chart_too_large");
        }

        using var files = new SubmissionFiles();
        await Save(replay, files.ReplayPath, token);
        await Save(chart, SubmissionFiles.ChartPath(files.ReplayPath), token);
        return verifier.Verify(files.ReplayPath) switch
        {
            PerformanceAssessment assessment =>
                TypedResults.Ok(ApiEnvelope<ReplayVerification>.Ok(ReplayVerification.From(assessment))),
            RejectionReason reason => ReplayProblems.Invalid(reason),
            VerificationFailure failure => ReplayProblems.Failure(failure)
        };
    }

    private static async Task Save(IFormFile file, string path, CancellationToken token)
    {
        await using var stream = File.OpenWrite(path);
        await file.CopyToAsync(stream, token);
    }
}
