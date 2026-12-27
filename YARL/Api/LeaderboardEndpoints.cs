using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using YARG.Core;
using YARG.Core.Chart;
using YARL.Accounts;
using YARL.Catalog;
using YARL.Provider;
using YARL.Standings;

namespace YARL.Api;

internal sealed record StandingsResponse(StandingResponse[] Entries, string? NextCursor);
internal sealed record CursorPosition(long ThroughId, int Offset, DateTimeOffset ExpiresAt);

internal sealed class LeaderboardEndpoints(StandingsStore standings, AccountStore accounts, SongCatalog catalog,
    IOptions<ProviderMetadataOptions> provider, TimeProvider clock, IHostEnvironment environment)
{
    private readonly ProviderCapabilities _capabilities = provider.Value.Capabilities;
    private readonly EphemeralDataProtectionProvider _cursors = new();

    public void Map(RouteGroupBuilder group)
    {
        group.MapGet("/replays/{entryId:long}", Download);
        group.MapGet("/song/{songHash}/solo", Solo);
        if (_capabilities.SupportsBand)
        {
            group.MapGet("/song/{songHash}/band", Band);
        }
        if (_capabilities.SupportsAccounts)
        {
            group.MapGet("/me/summary", Summary);
        }
    }

    private IResult Download(HttpRequest request, long entryId)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        request.HttpContext.Response.Headers.XContentTypeOptions = "nosniff";
        var replay = standings.ReadReplay(entryId, _capabilities.SupportsBand, song => catalog.Describe(song) != null);
        return replay == null ? ApiProblems.Error(404, "replay_not_found") :
            TypedResults.Bytes(replay, "application/octet-stream");
    }

    private IResult Solo(HttpRequest request, string songHash)
    {
        var query = request.Query;
        if ((query.TryGetValue("enginePreset", out var preset) &&
             (preset.Count != 1 || preset[0] != ProviderInfoResponse.PilotPreset)) ||
            !Named(query["gameMode"], out GameMode mode) ||
            !Named(query["instrument"], out Instrument instrument) ||
            !Named(query["difficulty"], out Difficulty difficulty) ||
            mode is GameMode.Menu or GameMode.ProGuitar || instrument == Instrument.EliteDrums ||
            !mode.PossibleInstruments().Contains(instrument) ||
            (difficulty == Difficulty.ExpertPlus && mode is not (GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums)))
        {
            return ApiProblems.Error(400, "invalid_board");
        }
        VocalChartSelection? vocal = null;
        if (mode is GameMode.Vocals or GameMode.PartyVocals)
        {
            if (!Named(query["vocalSelection"], out VocalChartSelection selection) ||
                (instrument != Instrument.PartyVocals && selection.ToSourceInstrument() != instrument))
            {
                return ApiProblems.Error(400, "invalid_board");
            }
            vocal = selection;
        }
        else if (query.ContainsKey("vocalSelection"))
        {
            return ApiProblems.Error(400, "invalid_board");
        }
        return Song(query, songHash, new Part(mode, instrument, difficulty, vocal));
    }

    private static bool Named<T>(string? name, out T value) where T : struct, Enum =>
        Enum.TryParse(name, out value) && Enum.GetName(value) is { } canonical && canonical == name;

    private IResult Band(HttpRequest request, string songHash) =>
        request.Query.ContainsKey("enginePreset")
            ? ApiProblems.Error(400, "invalid_board")
            : Song(request.Query, songHash, null);

    private IResult Song(IQueryCollection query, string songHash, Part? solo)
    {
        if (!SongHash.TryParse(songHash, out var hash))
        {
            return ApiProblems.Error(400, "invalid_song_hash");
        }
        if (catalog.Describe(hash) == null)
        {
            return ApiProblems.Error(404, "board_not_found");
        }
        var board = new Board(hash, solo);
        return Page(query, board, (limit, cursor) => standings.ReadBoard(board, limit, cursor));
    }

    private IResult Summary(HttpRequest request)
    {
        request.HttpContext.Response.Headers.CacheControl = "no-store";
        if (!AccountEndpoints.SecureTransport(request, environment))
        {
            return ApiProblems.Error(403, "https_required");
        }
        if (AccountEndpoints.Bearer(request) is not { } token || accounts.Authenticate(token) is not { } account)
        {
            return AccountEndpoints.Unauthorized(request);
        }
        if (request.Query.ContainsKey("enginePreset"))
        {
            return ApiProblems.Error(400, "invalid_board");
        }
        SongHash? song = null;
        if (request.Query.TryGetValue("songHash", out var value))
        {
            if (!SongHash.TryParse(value, out var hash))
            {
                return ApiProblems.Error(400, "invalid_song_hash");
            }
            if (catalog.Describe(hash) == null)
            {
                return ApiProblems.Error(404, "board_not_found");
            }
            song = hash;
        }
        var filter = new PersonalBoards(account.AccountId, song, _capabilities.SupportsBand);
        return Page(request.Query, filter, (limit, cursor) =>
            standings.ReadSummary(filter, limit, cursor, hash => catalog.Describe(hash) != null));
    }

    private IResult Page<T>(IQueryCollection query, T filter, Func<int, PageCursor<T>?, StandingsPage<T>> read)
        where T : struct
    {
        var limit = 25;
        if (query.TryGetValue("limit", out var size) &&
            (!int.TryParse(size, NumberStyles.None, CultureInfo.InvariantCulture, out limit) || limit is < 1 or > 100))
        {
            return ApiProblems.Error(400, "invalid_board");
        }

        // Separate protection purposes bind each cursor to its board or signed-in account and filters.
        var protector = _cursors.CreateProtector(filter.ToString()!);
        var now = clock.GetUtcNow();
        PageCursor<T>? cursor = null;
        if (query.TryGetValue("cursor", out var value))
        {
            if (value.Count != 1 || value[0] is not { Length: > 0 and <= 2048 } encoded)
            {
                return ApiProblems.Error(400, "invalid_cursor");
            }
            try
            {
                var position = JsonSerializer.Deserialize(protector.Unprotect(encoded), ApiJsonContext.Default.CursorPosition)!;
                if (position.ExpiresAt <= now)
                {
                    return ApiProblems.Error(409, "cursor_expired");
                }
                cursor = new(filter, position.ThroughId, position.Offset);
            }
            catch (CryptographicException)
            {
                return ApiProblems.Error(400, "invalid_cursor");
            }
        }

        var page = read(limit, cursor);
        var players = accounts.Lookup(page.Entries.SelectMany(e => e.Slots).Select(s => s.AccountId).OfType<string>());
        var entries = page.Entries.Select(e => StandingResponse.From(e, players)).ToArray();
        string? next = null;
        if (page.Next is { } after)
        {
            var position = new CursorPosition(after.ThroughId, after.Offset, now.AddMinutes(15));
            next = protector.Protect(JsonSerializer.Serialize(position, ApiJsonContext.Default.CursorPosition));
        }
        return TypedResults.Ok(ApiEnvelope<StandingsResponse>.Ok(new(entries, next)));
    }
}
