using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using YARG.Core;
using YARG.Core.Chart;
using YARL.Catalog;
using YARL.Verification;

namespace YARL.Standings;

internal sealed class StandingsStore
{
    private readonly string _connectionString;

    public StandingsStore(string path)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            ForeignKeys = true,
            Pooling = false
        }.ToString();
        using var db = Open();
        StandingsSchema.Initialize(db);
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }

    // Check after authentication but before applying today's version or catalog policy.
    public SubmissionDecision? Find(AuthorizedSubmission request)
    {
        using var db = Open();
        return Find(db, request);
    }

    public SubmissionDecision Record(AuthorizedSubmission request, PerformanceAssessment assessment)
    {
        using var db = Open();
        AppendIfNew(db, request, assessment);

        // History is append-only. The assigned ID fixes the original result even if a
        // concurrent writer has already changed the board by the time we read it.
        return Find(db, request)!;
    }

    // Only adds unseen keys. Find checks whether a retry matches the original request.
    internal static void AppendIfNew(SqliteConnection db, AuthorizedSubmission request, PerformanceAssessment assessment)
    {
        // An immediate transaction serializes conflicting submissions, never replay simulation.
        using var transaction = db.BeginTransaction(deferred: false);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT 1 FROM submissions WHERE request_key = $key";
        command.Parameters.AddWithValue("$key", request.Key);
        if (command.ExecuteScalar() == null)
        {
            Validate(request, assessment);
            Insert(command, request, assessment);
        }
        transaction.Commit();
    }

    private static void Validate(AuthorizedSubmission request, PerformanceAssessment assessment)
    {
        if (assessment.CatalogManifestSha256 is null ||
            assessment.Validator.Ruleset != request.Ruleset ||
            assessment.ReplayVersion != assessment.Validator.ReplayVersion ||
            assessment.EngineVersion != assessment.Validator.EngineVersion ||
            assessment.Players.Length != request.Accounts.Length)
        {
            throw new ArgumentException("Assessment must match the submitted roster, ruleset and trusted catalog.");
        }

        for (var i = 0; i < assessment.Players.Length; i++)
        {
            var player = assessment.Players[i];
            if (player.Slot != i || (player.GameMode is GameMode.Vocals or GameMode.PartyVocals) != player.VocalSelection.HasValue)
            {
                throw new ArgumentException("Invalid replay slot or vocal selection.");
            }
        }

        var policy = assessment.ReplayEligibility;
        if (policy.Status == EligibilityStatus.Indeterminate)
        {
            throw new InvalidOperationException("An unresolved replay cannot receive a final decision.");
        }
        if (policy.Status == EligibilityStatus.Ineligible && policy.Reasons.Length == 0)
        {
            throw new ArgumentException("A rejected submission requires a reason.");
        }
        if (policy.Status == EligibilityStatus.Eligible &&
            (!assessment.ScoreVerified || policy.Reasons.Length != 0 || assessment.CalculatedBandScore < 0 ||
             (assessment.Players.Length > 1 ? assessment.ExpertReferenceScore is not > 0 : assessment.ExpertReferenceScore != null)))
        {
            throw new ArgumentException("A credited submission requires verified points and a valid reference.");
        }
    }

    private static string Division(Board board) => board.Solo is { } part
        ? $"{part.Mode}/{part.Instrument}/{part.Difficulty}/{part.VocalSelection}"
        : "band";

    private static void Insert(SqliteCommand command, AuthorizedSubmission request, PerformanceAssessment assessment)
    {
        var board = Board.From(assessment);
        var validator = assessment.Validator;
        // Sorting ignores assignments while retaining every guest. JSON preserves opaque IDs.
        var competitor = JsonSerializer.Serialize(request.Accounts.Order(StringComparer.Ordinal).ToArray(),
            StandingsJsonContext.Default.StringArray);
        var reasons = assessment.ReplayEligibility.Reasons;
        command.CommandText = """
            INSERT INTO submissions (request_key, replay_sha256, song_hash, ruleset, division, competitor,
                score, reference, rejection, manifest_sha256, replay_version, engine_version, validator_build, core_build)
            VALUES ($key, $digest, $song, $ruleset, $division, $competitor, $score, $reference, $rejection,
                $manifest, $replay, $engine, $validator, $core)
            RETURNING id
            """;
        var parameters = command.Parameters;
        parameters.AddWithValue("$digest", request.ReplaySha256);
        parameters.AddWithValue("$song", board.Song.Value);
        parameters.AddWithValue("$ruleset", board.Ruleset);
        parameters.AddWithValue("$division", Division(board));
        parameters.AddWithValue("$competitor", competitor);
        parameters.AddWithValue("$score", assessment.CalculatedBandScore);
        parameters.AddWithValue("$reference", (object?) assessment.ExpertReferenceScore ?? DBNull.Value);
        parameters.AddWithValue("$rejection", reasons.Length == 0 ? DBNull.Value :
            JsonSerializer.Serialize(reasons, StandingsJsonContext.Default.EligibilityReasonArray));
        parameters.AddWithValue("$manifest", assessment.CatalogManifestSha256);
        parameters.AddWithValue("$replay", assessment.ReplayVersion);
        parameters.AddWithValue("$engine", assessment.EngineVersion);
        parameters.AddWithValue("$validator", (object?) validator.Build ?? DBNull.Value);
        parameters.AddWithValue("$core", (object?) validator.CoreBuild ?? DBNull.Value);
        var id = (long) command.ExecuteScalar()!;

        command.CommandText = """
            INSERT INTO submission_slots (submission_id, slot, account_id, mode, instrument, difficulty,
                vocal_selection, score, band_bonus)
            VALUES ($id, $slot, $account, $mode, $instrument, $difficulty, $vocal, $score, $bonus)
            """;
        foreach (var player in assessment.Players)
        {
            parameters.Clear();
            parameters.AddWithValue("$id", id);
            parameters.AddWithValue("$slot", player.Slot);
            parameters.AddWithValue("$account", (object?) request.Accounts[player.Slot] ?? DBNull.Value);
            parameters.AddWithValue("$mode", (int) player.GameMode);
            parameters.AddWithValue("$instrument", (int) player.Instrument);
            parameters.AddWithValue("$difficulty", (int) player.Difficulty);
            parameters.AddWithValue("$vocal", player.VocalSelection is { } vocal ? (int) vocal : DBNull.Value);
            parameters.AddWithValue("$score", player.CalculatedScore);
            parameters.AddWithValue("$bonus", player.CalculatedBandBonus);
            command.ExecuteNonQuery();
        }
    }

    private static SubmissionDecision? Find(SqliteConnection db, AuthorizedSubmission request)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, replay_sha256, ruleset, song_hash, competitor, rejection
            FROM submissions WHERE request_key = $key
            """;
        command.Parameters.AddWithValue("$key", request.Key);
        using var row = command.ExecuteReader();
        if (!row.Read())
        {
            return null;
        }

        var id = row.GetInt64(0);
        if (row.GetString(1) != request.ReplaySha256 || row.GetString(2) != request.Ruleset)
        {
            throw new SubmissionConflictException();
        }
        var song = new SongHash(row.GetString(3));
        var competitor = row.GetString(4);
        var rejection = row.IsDBNull(5) ? null : row.GetString(5);
        row.Close();

        var slots = ReadSlots(db, [id])[id];
        if (!slots.Select(s => s.AccountId).SequenceEqual(request.Accounts))
        {
            throw new SubmissionConflictException();
        }
        if (rejection != null)
        {
            return new(id, null, JsonSerializer.Deserialize(rejection, StandingsJsonContext.Default.EligibilityReasonArray)!);
        }

        var board = new Board(song, request.Ruleset, slots.Length == 1 ? slots[0].Part : null);
        var (best, rank) = Ranking.ForCompetitor(History(db, board, id), competitor);
        var bestSlots = best.Id == id ? slots : ReadSlots(db, [best.Id])[best.Id];
        return new(id, new Standing(best.Id, rank, best.Score, best.Reference, bestSlots), []);
    }

    public BoardPage ReadBoard(Board board, int limit = 25, BoardCursor? cursor = null)
    {
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
        if (cursor != null && (cursor.Board != board || cursor.Offset < 0))
        {
            throw new ArgumentException("Cursor does not match the board.", nameof(cursor));
        }

        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT coalesce(max(id), 0) FROM submissions";
        var through = cursor?.ThroughId ?? (long) command.ExecuteScalar()!;
        var offset = cursor?.Offset ?? 0;
        var page = Ranking.Rank(History(db, board, through)).Skip(offset).Take(limit + 1).ToArray();
        var slots = ReadSlots(db, page.Take(limit).Select(x => x.Result.Id).ToArray());
        var entries = page.Take(limit).Select(x => new Standing(x.Result.Id, x.Rank, x.Result.Score,
            x.Result.Reference, slots[x.Result.Id])).ToArray();
        return new(entries, page.Length > limit ? new BoardCursor(board, through, offset + limit) : null);
    }

    internal const string HistorySql = """
        SELECT id, competitor, score, reference FROM submissions
        WHERE song_hash = $song AND ruleset = $ruleset AND division = $division
            AND rejection IS NULL AND id <= $through
        """;

    private static IEnumerable<Result> History(SqliteConnection db, Board board, long through)
    {
        using var command = db.CreateCommand();
        command.CommandText = HistorySql;
        command.Parameters.AddWithValue("$song", board.Song.Value);
        command.Parameters.AddWithValue("$ruleset", board.Ruleset);
        command.Parameters.AddWithValue("$division", Division(board));
        command.Parameters.AddWithValue("$through", through);
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            yield return new(rows.GetInt64(0), rows.GetString(1), rows.GetInt64(2),
                rows.IsDBNull(3) ? null : rows.GetInt64(3));
        }
    }

    private static Dictionary<long, StandingSlot[]> ReadSlots(SqliteConnection db, long[] ids)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT submission_id, account_id, mode, instrument, difficulty, vocal_selection, score, band_bonus
            FROM submission_slots WHERE submission_id IN (SELECT value FROM json_each($ids))
            ORDER BY submission_id, slot
            """;
        command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids, StandingsJsonContext.Default.Int64Array));
        using var rows = command.ExecuteReader();
        var slots = new Dictionary<long, List<StandingSlot>>();
        while (rows.Read())
        {
            var id = rows.GetInt64(0);
            if (!slots.TryGetValue(id, out var group))
            {
                slots.Add(id, group = []);
            }
            var part = new Part((GameMode) rows.GetInt32(2), (Instrument) rows.GetInt32(3),
                (Difficulty) rows.GetInt32(4), rows.IsDBNull(5) ? null : (VocalChartSelection) rows.GetInt32(5));
            group.Add(new(rows.IsDBNull(1) ? null : rows.GetString(1), part, rows.GetInt32(6), rows.GetInt32(7)));
        }
        return slots.ToDictionary(x => x.Key, x => x.Value.ToArray());
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(long[]))]
[JsonSerializable(typeof(EligibilityReason[]))]
internal partial class StandingsJsonContext : JsonSerializerContext;
