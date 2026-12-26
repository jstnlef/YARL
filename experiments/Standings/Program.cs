using System.Security.Cryptography;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;
using YARG.Core;
using YARL.Catalog;
using YARL.Standings;
using YARL.Verification;

const int samples = 100;
using var sqlite = new SqliteConnection();
Console.Error.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.ProcessArchitecture}, " +
    $"AOT={!RuntimeFeature.IsDynamicCodeSupported}, server GC={GCSettings.IsServerGC}, SQLite {sqlite.ServerVersion}");
if (args is ["--reads"])
{
    Console.WriteLine("board,attempts,competitors,boards,operation,n,p50_ms,p95_ms,mean_alloc_bytes");
    foreach (var band in new[] { false, true })
    {
        var temp = Directory.CreateTempSubdirectory("yarl-reads-");
        try
        {
            var path = Path.Combine(temp.FullName, "pilot.sqlite");
            var store = new StandingsStore(path);
            var board = Board.From(Assessment(band));
            var filter = new PersonalBoards(Account(0), null, true);
            var single = filter with { Song = board.Song };
            var label = $"{(band ? "band" : "solo")},1000,100,100";
            Seed(path, board, 1000, 100, 100);
            if (store.ReadSummary(filter, 100).Entries.Length != 100 ||
                store.ReadSummary(single).Entries.Single().Rank !=
                store.ReadBoard(board, 100).Entries.Single(e => e.Slots[0].AccountId == Account(0)).Rank)
            {
                throw new InvalidDataException("Summary did not match public standings.");
            }
            Measure(label, "first", _ => store.ReadBoard(board));
            Measure(label, "summary-song", _ => store.ReadSummary(single));
            Measure(label, "summary-all", _ => store.ReadSummary(filter));
        }
        finally
        {
            temp.Delete(true);
        }
    }
    return;
}

if (args is ["--compare-writes"])
{
    Console.WriteLine("board,attempts,boards,index,operation,n,median_us,p95_us,p99_us,mean_us,wal_frames,db_bytes");
    foreach (var boards in new[] { 100, 10, 1 })
    {
        foreach (var band in new[] { false, true })
        {
            var temp = Directory.CreateTempSubdirectory("yarl-writes-");
            try
            {
                CompareWrites(temp.FullName, band, boards);
            }
            finally
            {
                temp.Delete(true);
            }
        }
    }
    return;
}

var compareIndex = args switch
{
    [] => false,
    ["--compare-index"] => true,
    _ => throw new ArgumentException("Choose --reads, --compare-index or --compare-writes")
};
Console.WriteLine("board,attempts,competitors,boards,operation,n,p50_ms,p95_ms,mean_alloc_bytes");
foreach (var (attempts, competitors, boards) in new[]
{
    (1_000, 100, 1), (1_000, 100, 100), (10_000, 1_000, 1),
    (10_000, 100, 1), (10_000, 10_000, 1), (100_000, 10_000, 1)
})
{
    foreach (var band in new[] { false, true })
    {
        var temp = Directory.CreateTempSubdirectory("yarl-standings-");
        try
        {
            Run(Path.Combine(temp.FullName, "pilot.sqlite"), band, attempts, competitors, boards, compareIndex);
        }
        finally
        {
            temp.Delete(true);
        }
    }
}

static void Run(string path, bool band, int attempts, int competitors, int boards, bool compareIndex)
{
    var store = new StandingsStore(path);
    if (compareIndex)
    {
        SetHistoryIndex(path, covering: false);
    }
    var assessment = Assessment(band);
    var board = Board.From(assessment);
    var label = $"{(band ? "band" : "solo")},{attempts},{competitors},{boards}";

    SubmissionIdentity Request()
    {
        var key = Guid.NewGuid();
        return new(key, SHA256.HashData(key.ToByteArray()), new byte[32],
            band ? [Account(0), Account(1), null] : [Account(0)]);
    }

    // Seed under one transaction, then close the connection. All measurements use the real store.
    var history = Seed(path, board, attempts, competitors, boards);
    var ranked = Ranking.Rank(history).ToArray();
    var expected = ranked.Take(25).Select(x => x.Result.Id);
    if (ranked.Length != competitors || !store.ReadBoard(board).Entries.Select(e => e.EntryId).SequenceEqual(expected))
    {
        throw new InvalidDataException("Seeded board failed validation.");
    }
    var first = store.ReadBoard(board);
    var last = first.Next! with { Offset = competitors - 25 };
    var retry = Request();
    var original = store.Record(retry, assessment);
    if (original.PersonalBest || store.Find(retry)?.Standing?.EntryId != original.Standing!.EntryId ||
        !store.ReadBoard(board, 25, last).Entries.Select(e => e.EntryId).SequenceEqual(ranked.TakeLast(25).Select(x => x.Result.Id)))
    {
        throw new InvalidDataException("Receipt or page failed validation.");
    }
    var miss = Request();
    var writes = Enumerable.Range(0, samples + 5).Select(_ => Request()).ToArray();

    if (compareIndex)
    {
        Measure(label, "original", _ => store.ReadBoard(board));
        var bytes = new FileInfo(path).Length;
        SetHistoryIndex(path, covering: true);
        Console.Error.WriteLine($"{label} database bytes {bytes} -> {new FileInfo(path).Length}");
        if (!store.ReadBoard(board).Entries.Select(e => e.EntryId).SequenceEqual(expected))
        {
            throw new InvalidDataException("Index comparison changed the board.");
        }
        Measure(label, "covering", _ => store.ReadBoard(board));
        return;
    }

    Measure(label, "first", _ => store.ReadBoard(board));
    Measure(label, "last", _ => store.ReadBoard(board, 25, last));
    Measure(label, "find-hit", _ => store.Find(retry));
    Measure(label, "find-miss", _ => store.Find(miss));
    Measure(label, "ranking-only", _ => Ranking.Rank(history).First());
    Measure(label, "record", i => store.Record(writes[i], assessment));
    if (attempts == 10_000 && competitors == 1_000)
    {
        using var start = new Barrier(5);
        var jobs = Enumerable.Range(0, 5).Select(worker => Task.Factory.StartNew(() =>
        {
            var requests = Enumerable.Range(0, samples + 5).Select(_ => Request()).ToArray();
            start.SignalAndWait();
            if (worker == 0)
            {
                Measure(label, "mixed-write", i => store.Record(requests[i], assessment));
            }
            else
            {
                Measure(label, $"mixed-read-{worker}", _ => store.ReadBoard(board));
            }
        }, TaskCreationOptions.LongRunning)).ToArray();
        Task.WaitAll(jobs);
    }

    if (store.Find(writes[^1]) is null || store.Find(retry)?.Standing?.EntryId != original.Standing.EntryId)
    {
        throw new InvalidDataException("Missing write or changed receipt.");
    }
}

static void Measure(string label, string operation, Action<int> action)
{
    var times = new double[samples];
    for (var i = 0; i < 5; i++)
    {
        action(i);
    }
    var before = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < samples; i++)
    {
        var start = Stopwatch.GetTimestamp();
        action(i + 5);
        times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }
    var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
    Array.Sort(times);
    Console.WriteLine($"{label},{operation},{samples},{(times[49] + times[50]) / 2:F4},{times[94]:F4},{bytes / samples}");
}

static PerformanceAssessment Assessment(bool band)
{
    var validator = ValidatorVersion.ForCurrentBuild();
    var players = Enumerable.Range(0, band ? 3 : 1).Select(i =>
        new PlayerAssessment(i, Instrument.FiveFretGuitar, GameMode.FiveFretGuitar, Difficulty.Expert,
            100, 100, 0, 0, true, null)).ToArray();
    ExpertReference reference = band ? new ExpertScore(600_000) : new NotApplicable();
    return new PerformanceAssessment(new SongHash(new string('0', 40)), new string('a', 64),
        validator.ReplayVersion, validator.EngineVersion, validator, true, players.Length * 100,
        players.Length * 100, 0, reference, players, new EligibilityDecision(EligibilityStatus.Eligible, []));
}

static void SetHistoryIndex(string path, bool covering)
{
    const string narrow = """
        CREATE INDEX board_history ON submissions(song_hash, division, id)
            WHERE rejection IS NULL;
        """;
    using (var db = Open(path))
    {
        using var command = db.CreateCommand();
        command.CommandText = "DROP INDEX board_history; " + (covering ? StandingsSchema.CreateHistoryIndex : narrow);
        command.ExecuteNonQuery();
    }
    VerifyHistoryPlan(path, covering);
}

static void VerifyHistoryPlan(string path, bool covering)
{
    using var db = Open(path);
    using var command = db.CreateCommand();
    command.CommandText = "EXPLAIN QUERY PLAN " + StandingsStore.HistorySql;
    command.Parameters.AddWithValue("$song", new string('0', 40));
    command.Parameters.AddWithValue("$receipt", DBNull.Value);
    command.Parameters.AddWithValue("$division", "band");
    command.Parameters.AddWithValue("$through", 100);
    using var plan = command.ExecuteReader();
    var expected = covering ? "USING COVERING INDEX board_history" : "USING INDEX board_history";
    if (!plan.Read() || !plan.GetString(3).Contains(expected))
    {
        throw new InvalidOperationException($"Expected a history plan {expected}.");
    }
}

static string Account(int index) => index.ToString("x32");

static SqliteConnection Open(string path)
{
    var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, ForeignKeys = true, Pooling = false }.ToString());
    db.Open();
    return db;
}

static Result[] Seed(string path, Board board, int attempts, int competitors, int boards)
{
    using var db = Open(path);
    using var command = db.CreateCommand();
    command.CommandText = "PRAGMA journal_mode";
    if ((string?) command.ExecuteScalar() != "wal")
    {
        throw new InvalidOperationException("Expected WAL.");
    }

    var band = board.Solo == null;
    using (var tx = db.BeginTransaction())
    {
        command.Transaction = tx;
        // Interleave songs. Each competitor returns once per round and can earn a different score.
        command.CommandText = """
            WITH RECURSIVE sequence(n) AS (VALUES(0) UNION ALL SELECT n+1 FROM sequence WHERE n+1 < $rows),
            attempts AS (SELECT n, n / $boards AS turn, n % $boards AS song FROM sequence),
            runs AS (SELECT *, 2*(turn % $competitors) AS player, 100000 + ((turn * 7919) % 95000) AS points FROM attempts)
            INSERT INTO submissions(request_key,replay_sha256,scoring_chart_sha256,song_hash,division,competitor,score,
                reference,manifest_sha256,replay_version,engine_version,validator_build,core_build)
            SELECT printf('00000000-0000-0000-0000-%012x',n), printf('%064x',n), printf('%064x',song), printf('%040x',song), $division,
                CASE WHEN $band THEN json_array(null,printf('%032x',player),printf('%032x',player+1))
                     ELSE json_array(printf('%032x',player)) END,
                CASE WHEN $band THEN 3 * points ELSE points END,
                CASE WHEN $band THEN 600000 + player * 3 END, printf('%064x',1),$replayVersion,$engineVersion,printf('%048x',1),printf('%048x',2)
            FROM runs;
            INSERT INTO submission_slots(submission_id,slot,account_id,mode,instrument,difficulty,score,band_bonus)
            SELECT id, slot, CASE WHEN slot < 2 THEN json_extract(competitor, '$[' || (slot + $band) || ']') END,
                0,0,4,score / (1 + 2 * $band),0
            FROM submissions CROSS JOIN (SELECT 0 AS slot UNION ALL SELECT 1 UNION ALL SELECT 2)
            WHERE slot = 0 OR $band;
            """;
        var validator = ValidatorVersion.ForCurrentBuild();
        command.Parameters.AddWithValue("$replayVersion", validator.ReplayVersion);
        command.Parameters.AddWithValue("$engineVersion", validator.EngineVersion);
        command.Parameters.AddWithValue("$rows", attempts * boards);
        command.Parameters.AddWithValue("$boards", boards);
        command.Parameters.AddWithValue("$competitors", competitors);
        command.Parameters.AddWithValue("$division", band ? "band" : "FiveFretGuitar/FiveFretGuitar/Expert/");
        command.Parameters.AddWithValue("$band", band);
        command.ExecuteNonQuery();
        tx.Commit();
    }
    command.Transaction = null;
    command.Parameters.Clear();
    command.CommandText = "SELECT id,competitor,score,reference FROM submissions WHERE song_hash = $song";
    command.Parameters.AddWithValue("$song", board.Song.Value);
    using var reader = command.ExecuteReader();
    var rows = new List<Result>(attempts);
    while (reader.Read())
    {
        rows.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2),
            reader.IsDBNull(3) ? null : reader.GetInt64(3)));
    }
    if (rows.Count != attempts)
    {
        throw new InvalidDataException("Unexpected board size.");
    }
    return rows.ToArray();
}

static void CompareWrites(string directory, bool band, int boards)
{
    const int initial = 100_000;
    const int commits = 2_000;
    const int frameSample = 1_000;
    var attempts = initial / boards;
    var competitors = attempts / 10;
    var label = $"{(band ? "band" : "solo")},{attempts},{boards}";
    var paths = new[] { Path.Combine(directory, "original.sqlite"), Path.Combine(directory, "covering.sqlite") };
    var stores = paths.Select(path => new StandingsStore(path)).ToArray();
    var baseAssessment = Assessment(band);
    var songs = Enumerable.Range(0, boards).Select(i =>
        baseAssessment with { SongHash = new SongHash(i.ToString("x40")) }).ToArray();

    // Maintain each index from the very first insert. Rebuilding just the wider index
    // after seeding would also change how tightly its pages are packed.
    SetHistoryIndex(paths[0], covering: false);
    VerifyHistoryPlan(paths[1], covering: true);
    foreach (var path in paths)
    {
        Seed(path, Board.From(baseAssessment), attempts, competitors, boards);
    }

    var random = new Random(34827);
    var requests = Enumerable.Range(0, 100 + commits + frameSample + 6 + samples).Select(i =>
    {
        var player = random.Next(competitors) * 2;
        var bytes = new byte[16];
        random.NextBytes(bytes);
        var request = new SubmissionIdentity(new Guid(bytes), SHA256.HashData(bytes), new byte[32],
            band ? [Account(player), Account(player + 1), null] : [Account(player)]);
        return (Request: request, Assessment: songs[i % boards]);
    }).ToArray();

    var frames = new long[2];
    var offset = 0;
    using (var original = Open(paths[0]))
    using (var covering = Open(paths[1]))
    {
        SqliteConnection[] connections = [original, covering];
        void Append(int db, int i)
        {
            var item = requests[i];
            StandingsStore.AppendIfNew(connections[db], item.Request, item.Assessment);
        }

        var times = TimePairs(100, commits, Append);
        // Count frames in a separate pass. Leave SQLite's normal checkpoints on during timing.
        for (var db = 0; db < 2; db++)
        {
            using var command = connections[db].CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE); PRAGMA wal_autocheckpoint = 0;";
            command.ExecuteNonQuery();
            for (var i = offset; i < offset + frameSample; i++)
            {
                Append(db, i);
            }
            command.CommandText = "PRAGMA wal_checkpoint(PASSIVE)";
            using var checkpoint = command.ExecuteReader();
            if (!checkpoint.Read() || checkpoint.GetInt32(0) != 0 || checkpoint.GetInt64(1) <= 0)
            {
                throw new InvalidDataException("WAL frame sample failed.");
            }
            frames[db] = checkpoint.GetInt64(1);
        }
        offset += frameSample;
        Report("commit", times);
    }

    // Close the kept-open writers before timing the complete production call.
    var receipts = new SubmissionDecision[2];
    var total = TimePairs(6, samples, (db, i) =>
    {
        var item = requests[i];
        receipts[db] = stores[db].Record(item.Request, item.Assessment);
    }, () =>
    {
        var a = receipts[0];
        var b = receipts[1];
        if (a.SubmissionId != b.SubmissionId || a.Standing == null || b.Standing == null ||
            a.Standing.EntryId != b.Standing.EntryId || a.Standing.Rank != b.Standing.Rank ||
            a.Standing.Score != b.Standing.Score || a.Standing.ExpertReferenceScore != b.Standing.ExpertReferenceScore ||
            !a.Standing.Slots.SequenceEqual(b.Standing.Slots))
        {
            throw new InvalidDataException("Index comparison changed the receipt.");
        }
    });
    foreach (var path in paths)
    {
        using var db = Open(path);
        using var command = db.CreateCommand();
        command.CommandText = "SELECT count(*) FROM submissions";
        if ((long) command.ExecuteScalar()! != initial + requests.Length)
        {
            throw new InvalidDataException("Unexpected number of committed submissions.");
        }
    }
    Report("record", total);

    double[][] TimePairs(int warmups, int count, Action<int, int> write, Action? check = null)
    {
        double[][] times = [new double[count], new double[count]];
        for (var i = -warmups; i < count; i++)
        {
            // Alternate the first writer for each pair to balance order effects.
            for (var j = 0; j < 2; j++)
            {
                var db = (i + j) & 1;
                var start = Stopwatch.GetTimestamp();
                write(db, offset);
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                if (i >= 0)
                {
                    times[db][i] = elapsed;
                }
            }
            check?.Invoke();
            offset++;
        }
        return times;
    }

    void Report(string operation, double[][] times)
    {
        for (var db = 0; db < 2; db++)
        {
            var sorted = times[db];
            Array.Sort(sorted);
            var n = sorted.Length;
            var name = db == 0 ? "original" : "covering";
            var median = (sorted[n / 2 - 1] + sorted[n / 2]) / 2;
            var wal = operation == "commit" ? frames[db].ToString() : "";
            Console.WriteLine($"{label},{name},{operation},{n},{median:F2},{sorted[n*95/100-1]:F2}," +
                $"{sorted[n*99/100-1]:F2},{sorted.Average():F2},{wal},{new FileInfo(paths[db]).Length}");
        }
    }
}
