using System;
using System.Net.Http;
using System.Net.Http.Headers;
using YARG.Core.Replays;
using YARL.Api;

namespace YARL.Experiments;

// Reference client for the proposed contract. The caller checks discovery, consent and
// sessions, supplies the original attempt, and disables automatic redirects on its client.
public static class SubmissionRequest
{
    public static HttpRequestMessage Create(SongStatusResponse status, Guid key,
        byte[] participantsJson, byte[] replay, byte[] scoringChart, string? gameVersion = null)
    {
        if (!status.SongEligible || !status.SubmissionAllowed)
        {
            throw new InvalidOperationException("Submissions are unavailable for this song.");
        }

        if (scoringChart.Length is 0 or > ScoringChartIO.MaxBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(scoringChart));
        }

        var form = new MultipartFormDataContent();
        form.Add(Part(participantsJson, "application/json"), "participants");
        if (gameVersion != null)
        {
            form.Add(new StringContent(gameVersion), "gameVersion");
        }
        form.Add(Part(replay, "application/octet-stream"), "replayFile", "attempt.replay");
        form.Add(Part(scoringChart, "application/octet-stream"), "scoringChart", "scoring.bin");

        var request = new HttpRequestMessage(HttpMethod.Post, "submissions") { Content = form };
        request.Headers.Add("Idempotency-Key", key.ToString("D"));
        return request;
    }

    private static ByteArrayContent Part(byte[] bytes, string mediaType)
    {
        var part = new ByteArrayContent(bytes);
        part.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        return part;
    }
}
