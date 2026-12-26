using System.Text.Json;
using Microsoft.Data.Sqlite;
using YARG.Core;
using YARG.Core.Chart;
using YARL.Catalog;
using YARL.Verification;

namespace YARL.Standings;

internal sealed class StandingsStore(LeaderboardDatabase database)
{
    public StandingsStore(string path) : this(new LeaderboardDatabase(path))
    {
    }

    // Check after authentication but before applying today's version or catalog policy.
    public SubmissionDecision? Find(SubmissionIdentity request)
    {
        using var db = database.Open();
        return Find(db, request);
    }

    public SubmissionDecision Record(SubmissionIdentity request, PerformanceAssessment assessment)
    {
        using var db = database.Open();
        AppendIfNew(db, request, assessment);

        // The assigned ID fixes the original result even if a
        // concurrent writer has already changed the board by the time we read it.
        return Find(db, request)!;
    }

    // Only adds unseen keys. Find checks whether a retry matches the original request.
    internal static void AppendIfNew(SqliteConnection db, SubmissionIdentity request, PerformanceAssessment assessment)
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

    private static void Validate(SubmissionIdentity request, PerformanceAssessment assessment)
    {
        if (assessment.CatalogManifestSha256 is null ||
            assessment.ReplayVersion != assessment.Validator.ReplayVersion ||
            assessment.EngineVersion != assessment.Validator.EngineVersion ||
            assessment.Players.Length != request.Accounts.Length)
        {
            throw new ArgumentException("Assessment must match the submitted roster, supported versions and trusted catalog.");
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
            (!assessment.ScoreVerified || policy.Reasons.Length != 0 || !assessment.ScoreInRange ||
             (assessment.Players.Length > 1 ? assessment.ExpertReferenceScore is not > 0 : assessment.ExpertReferenceScore != null)))
        {
            throw new ArgumentException("A credited submission requires verified points and a valid reference.");
        }
    }

    private static string Division(Board board) => board.Solo is { } part
        ? $"{part.Mode}/{part.Instrument}/{part.Difficulty}/{part.VocalSelection}"
        : "band";

    private static void Insert(SqliteCommand command, SubmissionIdentity request, PerformanceAssessment assessment)
    {
        var board = Board.From(assessment);
        var validator = assessment.Validator;
        // Sorting ignores assignments while retaining every guest. JSON preserves opaque IDs.
        var competitor = JsonSerializer.Serialize(request.Accounts.Order(StringComparer.Ordinal).ToArray(),
            DatabaseJsonContext.Default.StringArray);
        var reasons = assessment.ReplayEligibility.Reasons;
        command.CommandText = """
            INSERT INTO submissions (request_key, replay_sha256, scoring_chart_sha256, song_hash, game_version, division, competitor,
                score, reference, rejection, manifest_sha256, replay_version, engine_version, validator_build, core_build)
            VALUES ($key, $digest, $chart, $song, $game, $division, $competitor, $score, $reference, $rejection,
                $manifest, $replay, $engine, $validator, $core)
            ON CONFLICT(replay_sha256) DO NOTHING
            RETURNING id
            """;
        var parameters = command.Parameters;
        parameters.AddWithValue("$digest", request.ReplaySha256);
        parameters.AddWithValue("$chart", request.ScoringChartSha256);
        parameters.AddWithValue("$song", board.Song.Value);
        parameters.AddWithValue("$game", (object?) request.GameVersion ?? DBNull.Value);
        parameters.AddWithValue("$division", Division(board));
        parameters.AddWithValue("$competitor", competitor);
        parameters.AddWithValue("$score", assessment.CalculatedBandScore);
        parameters.AddWithValue("$reference", (object?) assessment.ExpertReferenceScore ?? DBNull.Value);
        parameters.AddWithValue("$rejection", reasons.Length == 0 ? DBNull.Value :
            JsonSerializer.Serialize(reasons, DatabaseJsonContext.Default.EligibilityReasonArray));
        parameters.AddWithValue("$manifest", assessment.CatalogManifestSha256);
        parameters.AddWithValue("$replay", assessment.ReplayVersion);
        parameters.AddWithValue("$engine", assessment.EngineVersion);
        parameters.AddWithValue("$validator", (object?) validator.Build ?? DBNull.Value);
        parameters.AddWithValue("$core", (object?) validator.CoreBuild ?? DBNull.Value);
        if (command.ExecuteScalar() is not long id)
        {
            throw new ReplayReuseException();
        }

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

    private static SubmissionDecision? Find(SqliteConnection db, SubmissionIdentity request)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT id, replay_sha256, scoring_chart_sha256, song_hash, competitor, rejection
            FROM submissions WHERE request_key = $key
            """;
        command.Parameters.AddWithValue("$key", request.Key);
        using var row = command.ExecuteReader();
        if (!row.Read())
        {
            // Avoid repeating simulation. The unique constraint also covers concurrent first uploads.
            row.Close();
            command.CommandText = """
                SELECT 1 FROM submissions
                WHERE replay_sha256 = $digest AND request_key <> $key
                """;
            command.Parameters.AddWithValue("$digest", request.ReplaySha256);
            if (command.ExecuteScalar() != null)
            {
                throw new ReplayReuseException();
            }
            return null;
        }

        var id = row.GetInt64(0);
        if (row.GetString(1) != request.ReplaySha256 || row.GetString(2) != request.ScoringChartSha256)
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
        var board = new Board(song, slots.Length == 1 ? slots[0].Part : null);
        if (rejection != null)
        {
            return new(id, board, null, JsonSerializer.Deserialize(rejection, DatabaseJsonContext.Default.EligibilityReasonArray)!);
        }

        var (best, rank) = Ranking.ForCompetitor(History(db, board, id, receipt: true), competitor);
        var bestSlots = best.Id == id ? slots : ReadSlots(db, [best.Id])[best.Id];
        return new(id, board, new Standing(best.Id, board, rank, best.Score, best.Reference, bestSlots), []);
    }

    private static (long Through, int Offset) Snapshot<T>(SqliteConnection db, T filter, int limit,
        PageCursor<T>? cursor) where T : struct
    {
        if (limit is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(limit));
        }
        if (cursor != null)
        {
            if (!cursor.Filter.Equals(filter) || cursor.Offset < 0 || cursor.ThroughId < 0)
            {
                throw new ArgumentException("Cursor does not match the query.", nameof(cursor));
            }
            return (cursor.ThroughId, cursor.Offset);
        }
        using var command = db.CreateCommand();
        command.CommandText = "SELECT coalesce(max(id), 0) FROM submissions";
        return ((long) command.ExecuteScalar()!, 0);
    }

    public StandingsPage<Board> ReadBoard(Board board, int limit = 25, PageCursor<Board>? cursor = null)
    {
        using var db = database.Open();
        var (through, offset) = Snapshot(db, board, limit, cursor);
        var page = Ranking.Rank(History(db, board, through)).Skip(offset).Take(limit + 1).ToArray();
        var slots = ReadSlots(db, page.Take(limit).Select(x => x.Result.Id).ToArray());
        var entries = page.Take(limit).Select(x => new Standing(x.Result.Id, board, x.Rank, x.Result.Score,
            x.Result.Reference, slots[x.Result.Id])).ToArray();
        return new(entries, page.Length > limit ? new(board, through, offset + limit) : null);
    }

    public StandingsPage<PersonalBoards> ReadSummary(PersonalBoards filter, int limit = 25,
        PageCursor<PersonalBoards>? cursor = null, Func<SongHash, bool>? available = null)
    {
        using var db = database.Open();
        var (through, offset) = Snapshot(db, filter, limit, cursor);
        var bests = new Dictionary<(Board Board, string Competitor), Result>();
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT s.id, s.song_hash, s.competitor, s.score, s.reference,
                   p.mode, p.instrument, p.difficulty, p.vocal_selection
            FROM submission_slots p JOIN submissions s ON s.id = p.submission_id
            WHERE p.account_id = $account AND p.submission_id <= $through
              AND s.rejection IS NULL AND s.retired_after_id IS NULL
            """;
        command.Parameters.AddWithValue("$account", filter.AccountId);
        command.Parameters.AddWithValue("$through", through);
        if (filter.Song is { } song)
        {
            command.CommandText += " AND s.song_hash = $song";
            command.Parameters.AddWithValue("$song", song.Value);
        }
        if (!filter.IncludeBands)
        {
            command.CommandText += " AND s.division <> 'band'";
        }
        using (var rows = command.ExecuteReader())
        {
            while (rows.Read())
            {
                var result = new Result(rows.GetInt64(0), rows.GetString(2), rows.GetInt64(3),
                    rows.IsDBNull(4) ? null : rows.GetInt64(4));
                var board = new Board(new SongHash(rows.GetString(1)),
                    result.Reference == null ? ReadPart(rows, 5) : null);
                var key = (board, result.Competitor);
                if (!bests.TryGetValue(key, out var previous) || Ranking.Compare(result, previous) < 0)
                {
                    bests[key] = result;
                }
            }
        }

        // A player may belong to several bands on the same board. Rank that board once per page.
        var page = bests.Where(x => available == null || available(x.Key.Board.Song))
            .OrderByDescending(x => x.Value.Id).Skip(offset).Take(limit + 1).ToArray();
        var selected = page.Take(limit).ToArray();
        var slots = ReadSlots(db, selected.Select(x => x.Value.Id).ToArray());
        var ranks = new Dictionary<long, int>();
        foreach (var group in selected.GroupBy(x => x.Key.Board))
        {
            var history = History(db, group.Key, through);
            if (group.Count() == 1)
            {
                var entry = group.First();
                ranks[entry.Value.Id] = Ranking.ForCompetitor(history, entry.Key.Competitor).Rank;
                continue;
            }
            var needed = group.Select(x => x.Value.Id).ToHashSet();
            foreach (var (result, rank) in Ranking.Rank(history))
            {
                if (needed.Remove(result.Id))
                {
                    ranks[result.Id] = rank;
                    if (needed.Count == 0)
                    {
                        break;
                    }
                }
            }
        }
        var entries = selected.Select(x => new Standing(x.Value.Id, x.Key.Board, ranks[x.Value.Id],
            x.Value.Score, x.Value.Reference, slots[x.Value.Id])).ToArray();
        return new(entries, page.Length > limit ? new(filter, through, offset + limit) : null);
    }

    internal const string HistorySql = """
        SELECT id, competitor, score, reference FROM submissions
        WHERE song_hash = $song AND division = $division
            AND rejection IS NULL AND id <= $through
            AND (retired_after_id IS NULL OR retired_after_id >= $receipt)
        """;

    private static IEnumerable<Result> History(SqliteConnection db, Board board, long through, bool receipt = false)
    {
        using var command = db.CreateCommand();
        command.CommandText = HistorySql;
        // A receipt includes scores still active when that submission was decided.
        // Live boards pass NULL, excluding all retired scores even before the next upload.
        command.Parameters.AddWithValue("$receipt", receipt ? through : DBNull.Value);
        command.Parameters.AddWithValue("$song", board.Song.Value);
        command.Parameters.AddWithValue("$division", Division(board));
        command.Parameters.AddWithValue("$through", through);
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            yield return new(rows.GetInt64(0), rows.GetString(1), rows.GetInt64(2),
                rows.IsDBNull(3) ? null : rows.GetInt64(3));
        }
    }

    private static Part ReadPart(SqliteDataReader row, int start) =>
        new((GameMode) row.GetInt32(start), (Instrument) row.GetInt32(start + 1),
            (Difficulty) row.GetInt32(start + 2),
            row.IsDBNull(start + 3) ? null : (VocalChartSelection) row.GetInt32(start + 3));

    private static Dictionary<long, StandingSlot[]> ReadSlots(SqliteConnection db, long[] ids)
    {
        if (ids.Length == 0)
        {
            return [];
        }
        using var command = db.CreateCommand();
        command.CommandText = """
            SELECT submission_id, account_id, mode, instrument, difficulty, vocal_selection, score, band_bonus
            FROM submission_slots WHERE submission_id IN (SELECT value FROM json_each($ids))
            ORDER BY submission_id, slot
            """;
        command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids, DatabaseJsonContext.Default.Int64Array));
        using var rows = command.ExecuteReader();
        var slots = new Dictionary<long, List<StandingSlot>>();
        while (rows.Read())
        {
            var id = rows.GetInt64(0);
            if (!slots.TryGetValue(id, out var group))
            {
                slots.Add(id, group = []);
            }
            var part = ReadPart(rows, 2);
            group.Add(new(rows.IsDBNull(1) ? null : rows.GetString(1), part, rows.GetInt32(6), rows.GetInt32(7)));
        }
        return slots.ToDictionary(x => x.Key, x => x.Value.ToArray());
    }
}
