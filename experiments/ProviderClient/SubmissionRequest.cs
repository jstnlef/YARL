using System;
using System.Net.Http;
using System.Net.Http.Headers;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARL.Api;

namespace YARL.Experiments;

// Reference client for the proposed contract. The caller checks discovery, consent and
// sessions, supplies the original attempt, and disables automatic redirects on its client.
public static class SubmissionRequest
{
    // SongEntry.Playlist can contain a local directory. Only pass a known authored label.
    public static SongDisplayMetadata MetadataFor(SongEntry song, string? authoredPlaylist = null) =>
        new(song.Album.Original == SongMetadata.DEFAULT_ALBUM ? null : song.Album.Original,
            song.UnmodifiedYear == SongMetadata.DEFAULT_YEAR ? null : song.UnmodifiedYear,
            song.RawGenre.Length == 0 ? null : song.RawGenre.Original,
            song.Source.Original == SongMetadata.DEFAULT_SOURCE ? null : song.Source.Original,
            authoredPlaylist);

    public static HttpRequestMessage Create(SongStatusResponse status, Guid key,
        byte[] participantsJson, byte[] replay, byte[] scoringChart, string? gameVersion = null,
        SongDisplayMetadata? songMetadata = null)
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
        if (songMetadata != null)
        {
            var json = songMetadata.ToUtf8Json();
            if (json.Length <= SongDisplayMetadata.MaxBytes)
            {
                form.Add(Part(json, "application/json"), "songMetadata");
            }
        }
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
