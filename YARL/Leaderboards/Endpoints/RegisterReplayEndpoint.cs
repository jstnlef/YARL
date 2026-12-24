using Microsoft.AspNetCore.Mvc;
using YARL.Leaderboards.Contracts;
using YARL.Leaderboards.Services;

namespace YARL.Leaderboards.Endpoints;

internal static class RegisterReplayEndpoint
{
    private const int MaxBytes = 32 * 1024 * 1024;

    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/replay/register", Handle)
            .WithMetadata(new RequestSizeLimitAttribute(MaxBytes + 65536));

    private static async Task<IResult> Handle(HttpRequest request, ReplayVerifier verifier, CancellationToken token)
    {
        if (request.HttpContext.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip))
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        if (request.Headers.ContainsKey("Origin"))
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);
        if (!request.HasFormContentType)
            return Error("multipart_required");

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
            return Error("replay_only_required");

        var path = Path.GetTempFileName();
        try
        {
            await using (var stream = File.OpenWrite(path))
                await file.CopyToAsync(stream, token);

            var (result, error) = verifier.Verify(path);
            return result is null ? Error(error!) : TypedResults.Ok(ApiEnvelope<ReplayVerification>.Ok(result));
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static IResult Error(string code) =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["replayFile"] = [code] });
}
