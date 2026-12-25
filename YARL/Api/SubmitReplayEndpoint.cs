using Microsoft.AspNetCore.Mvc;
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
        if (request.HttpContext.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip))
        {
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (request.Headers.ContainsKey("Origin"))
        {
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        }
        if (!request.HasFormContentType)
        {
            return Error("multipart_required");
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(token);
        }
        catch (InvalidDataException)
        {
            return Error("invalid_form");
        }
        if (form.Files.Count != 1 || form.Files["replayFile"] is not { } file ||
            file.Length is <= 0 or > MaxBytes || form.Keys.Any(key => key != "reqType") ||
            (form.ContainsKey("reqType") && form["reqType"] != "replayOnly"))
        {
            return Error("replay_only_required");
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
                RejectionReason reason => Error(Code(reason)),
                VerificationFailure failure => Error(Code(failure))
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
        RejectionReason.UnofficialSong => "unofficial_song",
        RejectionReason.InvalidSpeed => "invalid_speed",
        RejectionReason.InvalidInputs => "invalid_inputs",
        RejectionReason.InvalidPause => "invalid_pause",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static string Code(VerificationFailure value) => value switch
    {
        VerificationFailure.ChartUnavailable => "chart_unavailable",
        VerificationFailure.SimulationFailed => "simulation_failed",
        VerificationFailure.IncompleteSimulation => "incomplete_simulation",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    private static IResult Error(string code) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["replayFile"] = [code] });
}
