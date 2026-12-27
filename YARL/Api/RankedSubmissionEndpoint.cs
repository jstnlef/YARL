using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;
using YARG.Core.Replays;
using YARL.Accounts;
using YARL.Standings;
using YARL.Verification;

namespace YARL.Api;

internal static class RankedSubmissionEndpoint
{
    public static void Map(IEndpointRouteBuilder endpoints) =>
        endpoints.MapPost("/submissions", Handle)
            .RequireRateLimiting(ApiRateLimits.Ranked)
            .WithMetadata(new RequestSizeLimitAttribute(SubmissionFiles.MaxRequestBytes));

    private static async Task<IResult> Handle(HttpRequest request, SubmissionAuthentication authentication,
        RankedSubmission submissions, AccountStore accounts, CancellationToken token)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        if ((request.HttpContext.Connection.RemoteIpAddress is { } ip && !IPAddress.IsLoopback(ip)) ||
            request.Headers.ContainsKey("Origin"))
        {
            return ApiProblems.Error(403, "local_pilot_only");
        }
        var keys = request.Headers["Idempotency-Key"];
        if (request.Headers.ContainsKey("Authorization") || keys.Count != 1 ||
            !Guid.TryParseExact(keys[0], "D", out var key) || key == Guid.Empty)
        {
            return ApiProblems.Error(400, "invalid_form");
        }
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) ||
            !type.MediaType.Equals("multipart/form-data", StringComparison.OrdinalIgnoreCase) ||
            HeaderUtilities.RemoveQuotes(type.Boundary).Value is not { Length: > 0 and <= 128 } boundary)
        {
            return ApiProblems.Error(415, "multipart_required");
        }

        using var files = new SubmissionFiles();
        var upload = await Read(request.Body, boundary, authentication, key, files.ReplayPath, token);
        return upload switch
        {
            IResult error => error,
            SubmissionIdentity identity => Respond(await submissions.Evaluate(identity, files.ReplayPath, token), accounts)
        };
    }

    private static IResult Respond(SubmissionOutcome outcome, AccountStore accounts) => outcome switch
    {
        SubmissionDecision decision => TypedResults.Ok(
            ApiEnvelope<SubmissionResponse>.Ok(SubmissionResponse.From(decision, accounts))),
        SubmissionError.IdempotencyConflict => ApiProblems.Error(409, "idempotency_conflict"),
        SubmissionError.ReplayAlreadySubmitted => ApiProblems.Error(409, "replay_already_submitted"),
        SubmissionError.ScoreOutOfRange => ApiProblems.Error(422, "score_out_of_range"),
        SubmissionError.EligibilityUnresolved => ApiProblems.Error(422, "eligibility_unresolved"),
        SubmissionError => throw new ArgumentOutOfRangeException(nameof(outcome)),
        RejectionReason reason => ReplayProblems.Invalid(reason),
        VerificationFailure failure => ReplayProblems.Failure(failure)
    };

    private union Upload(SubmissionIdentity, IResult);

    private static async Task<Upload> Read(Stream body, string boundary, SubmissionAuthentication authentication,
        Guid key, string path, CancellationToken token)
    {
        try
        {
            return await ReadParts(new MultipartReader(boundary, body), authentication, key, path, token);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == 413)
        {
            return ApiProblems.Error(413, "submission_too_large");
        }
        catch (InvalidDataException)
        {
            return ApiProblems.Error(400, "invalid_form");
        }
        catch (IOException) when (!token.IsCancellationRequested)
        {
            // MultipartReader reports a truncated boundary as an IOException.
            return ApiProblems.Error(400, "invalid_form");
        }
    }

    private static async Task<Upload> ReadParts(MultipartReader reader, SubmissionAuthentication authentication,
        Guid key, string path, CancellationToken token)
    {
        var fields = new HashSet<string>(StringComparer.Ordinal);
        AuthenticatedRoster? roster = null;
        string? gameVersion = null;
        byte[]? digest = null;
        byte[]? chartDigest = null;
        while (await reader.ReadNextSectionAsync(token) is { } section)
        {
            if (!ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition) ||
                !disposition.DispositionType.Equals("form-data", StringComparison.OrdinalIgnoreCase) ||
                HeaderUtilities.RemoveQuotes(disposition.Name).Value is not { } name || !fields.Add(name))
            {
                return ApiProblems.Error(400, "invalid_form");
            }
            switch (name)
            {
                case "songMetadata":
                    if (!IsJson(section) || !await ValidMetadata(section.Body, token))
                    {
                        return ApiProblems.Invalid(name, "invalid_form");
                    }
                    break;
                case "participants":
                    if (!IsJson(section))
                    {
                        return ApiProblems.Error(400, "invalid_form");
                    }
                    var json = await Field(section.Body, SubmissionAuthentication.MaxBytes, token);
                    switch (authentication.Check(json.Span))
                    {
                        case AuthenticatedRoster linked:
                            roster = linked;
                            break;
                        case ExpiredSessions expired:
                            return ApiProblems.Error(401, "session_expired", expired.Slots.ToDictionary(
                                i => $"participants[{i}].token", _ => new[] { "session_expired" }));
                        case ClaimError.InvalidClaims:
                            return ApiProblems.Error(403, "invalid_claims");
                        case ClaimError.InvalidForm:
                            return ApiProblems.Error(400, "invalid_form");
                    }
                    break;
                case "gameVersion":
                    gameVersion = Encoding.UTF8.GetString((await Field(section.Body, 1024, token)).Span);
                    break;
                case "replayFile":
                case "scoringChart":
                    if (!MediaTypeHeaderValue.TryParse(section.ContentType, out var fileType) ||
                        !fileType.MediaType.Equals("application/octet-stream", StringComparison.OrdinalIgnoreCase))
                    {
                        return ApiProblems.Error(400, "invalid_form");
                    }
                    bool chart = name == "scoringChart";
                    switch (await SaveFile(section.Body, path, chart, token))
                    {
                        case IResult error:
                            return error;
                        case byte[] sha256 when chart:
                            chartDigest = sha256;
                            break;
                        case byte[] sha256:
                            digest = sha256;
                            break;
                    }
                    break;
                default:
                    return ApiProblems.Error(400, "invalid_form");
            }
        }

        if (roster == null || digest == null || chartDigest == null)
        {
            return ApiProblems.Error(400, "invalid_form");
        }
        return new SubmissionIdentity(key, digest, chartDigest, roster.Accounts)
        {
            GameVersion = gameVersion,
            PublishReplay = roster.PublishReplay
        };
    }

    private static bool IsJson(MultipartSection section) =>
        MediaTypeHeaderValue.TryParse(section.ContentType, out var type) &&
        type.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase) &&
        (!type.Charset.HasValue || HeaderUtilities.RemoveQuotes(type.Charset).Equals("utf-8", StringComparison.OrdinalIgnoreCase));

    // Validate the shared contract. The official catalog owns all display data.
    private static async Task<bool> ValidMetadata(Stream body, CancellationToken token)
    {
        try
        {
            var json = await Field(body, SongDisplayMetadata.MaxBytes, token);
            return JsonSerializer.Deserialize(json.Span, SubmissionJsonContext.Default.SongDisplayMetadata) != null;
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            return false;
        }
    }

    private static async Task<ReadOnlyMemory<byte>> Field(Stream stream, int limit, CancellationToken token)
    {
        var buffer = new byte[limit + 1];
        var size = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, token);
        if (size > limit)
        {
            throw new InvalidDataException();
        }
        return buffer.AsMemory(0, size);
    }

    private union SavedFile(byte[], IResult);

    private static async Task<SavedFile> SaveFile(Stream body, string replayPath, bool chart, CancellationToken token)
    {
        var limit = chart ? ScoringChartIO.MaxBytes : ReplayVerifier.MaxReplayBytes;
        var path = chart ? SubmissionFiles.ChartPath(replayPath) : replayPath;
        await using var output = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        var total = 0;
        int count;
        while ((count = await body.ReadAsync(buffer, token)) > 0)
        {
            total += count;
            if (total > limit)
            {
                return ApiProblems.Error(413, chart ? "scoring_chart_too_large" : "replay_too_large");
            }
            sha.AppendData(buffer, 0, count);
            try
            {
                await output.WriteAsync(buffer.AsMemory(0, count), token);
            }
            catch (IOException)
            {
                return ApiProblems.Error(503, "provider_unavailable", retryable: true);
            }
        }
        if (total == 0)
        {
            throw new InvalidDataException();
        }
        return sha.GetHashAndReset();
    }
}
