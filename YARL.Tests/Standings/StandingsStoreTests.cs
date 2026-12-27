using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using YARG.Core;
using YARG.Core.Chart;
using YARL.Catalog;
using YARL.Standings;
using YARL.Verification;

namespace YARL.Tests.Standings;

public sealed class StandingsStoreTests : IDisposable
{
    private static readonly SongHash Song = new(TestApiFactory.KnownSongHash);
    private static readonly ValidatorVersion Validator = ValidatorVersion.ForCurrentBuild();
    private static readonly Part Guitar = new(GameMode.FiveFretGuitar, Instrument.FiveFretGuitar, Difficulty.Expert);
    private static readonly Board Solo = new(Song, Guitar);
    private static readonly Board Band = new(Song);
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly string _path;
    private readonly StandingsStore _store;

    public StandingsStoreTests()
    {
        _path = Path.Combine(_root.FullName, "standings.sqlite");
        _store = new(_path);
    }

    public void Dispose() => _root.Delete(true);

    private static SubmissionIdentity Request(params string?[] accounts) =>
        new(Guid.NewGuid(), SHA256.HashData(Guid.NewGuid().ToByteArray()), new byte[32], [.. accounts]);

    private static PerformanceAssessment Assessment(int score, long? reference = null, int count = 1,
        int bonus = 0, Part? first = null)
    {
        var players = new PlayerAssessment[count];
        for (var i = 0; i < count; i++)
        {
            var part = i == 0 ? first ?? Guitar : Guitar;
            var points = i == 0 ? score : 0;
            var extra = i == 0 ? bonus : 0;
            players[i] = new(i, part.Instrument, part.Mode, part.Difficulty, points, points, extra, extra, true,
                part.VocalSelection);
        }
        ExpertReference expert = reference.HasValue ? new ExpertScore(reference.Value) : new NotApplicable();
        return new(Song, new string('a', 64), Validator.ReplayVersion, Validator.EngineVersion, Validator,
            true, score, score, bonus, expert, players, new(EligibilityStatus.Eligible, []));
    }

    private static SubmissionIdentity Public(byte[] recording, params string?[] accounts) =>
        new(Guid.NewGuid(), SHA256.HashData(recording), new byte[32], [.. accounts]) { PublishReplay = true };

    [Fact]
    public void OnlyTheCurrentConsentingBestIsDownloadable()
    {
        byte[] bytes = [1, 2, 3];
        var first = Public(bytes, "Alice");
        var score = _store.Record(first, Assessment(300), bytes);
        var id = score.SubmissionId;
        Assert.True(score.Standing!.HasReplay);
        Assert.Equal(bytes, new StandingsStore(_path).ReadReplay(id, false, song => song == Song));
        Assert.Null(_store.ReadReplay(id, true, _ => false));
        var tied = _store.Record(Public([4], "Alice"), Assessment(300), [4]);
        Assert.Equal(id, tied.Standing!.EntryId);
        Assert.Null(_store.ReadReplay(tied.SubmissionId, true, _ => true));
        Assert.True(Assert.Single(_store.ReadSummary(new("Alice", null, true)).Entries).HasReplay);

        var replacement = _store.Record(Public([5], "Alice"), Assessment(400), [5]);
        Assert.Null(_store.ReadReplay(id, true, _ => true));
        Assert.True(replacement.Standing!.HasReplay);
        var latest = _store.Record(Request("Alice"), Assessment(500));
        Assert.False(latest.Standing!.HasReplay);
        Assert.Null(_store.ReadReplay(replacement.SubmissionId, true, _ => true));
        Assert.False(_store.Record(first, Assessment(300), bytes).Standing!.HasReplay);
        Assert.False(Assert.Single(_store.ReadBoard(Solo).Entries).HasReplay);
        Assert.Null(_store.ReadReplay(id, true, _ => true));

        var lower = _store.Record(Public([6], "Alice"), Assessment(450), [6]);
        Assert.False(lower.Standing!.HasReplay);
        Assert.Null(_store.ReadReplay(lower.SubmissionId, true, _ => true));
    }

    [Fact]
    public void PublicationUsesNormalizedBandPointsAndNeverAcceptsGuestOrSubstitutedBytes()
    {
        var best = _store.Record(Public([1], "Alice", "Bob"), Assessment(100, 200, 2), [1]);
        var lower = _store.Record(Public([2], "Bob", "Alice"), Assessment(200, 500, 2), [2]);
        Assert.False(lower.PersonalBest);
        Assert.Null(_store.ReadReplay(best.SubmissionId, false, _ => true));
        Assert.Equal(new byte[] { 1 }, _store.ReadReplay(best.SubmissionId, true, _ => true));
        Assert.Null(_store.ReadReplay(lower.SubmissionId, true, _ => true));
        Assert.Throws<ArgumentException>(() => _store.Record(Public([3], "Alice", null), Assessment(100, 100, 2), [3]));
        Assert.Throws<ArgumentException>(() => _store.Record(Public([4], "Alice"), Assessment(100), [5]));
    }

    [Fact]
    public void FirstBestWinsTiesAndOldReceiptsSurviveRestart()
    {
        var first = _store.Record(Request("Alice"), Assessment(300));
        var tie = _store.Record(Request("Alice"), Assessment(300));
        var lower = Request("Alice");
        var original = _store.Record(lower, Assessment(100));
        Assert.True(first.PersonalBest);
        Assert.False(tie.PersonalBest);
        Assert.False(original.PersonalBest);
        Assert.Equal(first.SubmissionId, original.Standing!.EntryId);
        Assert.Equal(first.SubmissionId, tie.Standing!.EntryId);
        _store.Record(Request("Bob"), Assessment(500));
        var improved = _store.Record(Request("Alice"), Assessment(400));
        Assert.Equal(2, improved.Standing!.Rank);

        var reopened = new StandingsStore(_path);
        var retry = reopened.Find(lower)!;
        Assert.Equal(original.SubmissionId, retry.SubmissionId);
        Assert.Equal(1, retry.Standing!.Rank);
        Assert.Equal(300, retry.Standing.Score);
        Assert.Equal([500L, 400L], reopened.ReadBoard(Solo).Entries.Select(e => e.Score));
    }

    [Fact]
    public void PaginationPreservesTiesAndSnapshotAcrossNewSubmissions()
    {
        _store.Record(Request("Alice"), Assessment(400));
        _store.Record(Request("Bob"), Assessment(400));
        _store.Record(Request("Charlie"), Assessment(200));
        var page = _store.ReadBoard(Solo, 1);
        Assert.Equal("Alice", Assert.Single(page.Entries).Slots.Single().AccountId);
        Assert.NotNull(page.Next);
        _store.Record(Request("Charlie"), Assessment(600));
        _store.Record(Request("Dave"), Assessment(500));
        var rest = _store.ReadBoard(Solo, 2, page.Next);
        Assert.Equal([1, 3], rest.Entries.Select(e => e.Rank));
        Assert.Equal([400L, 200L], rest.Entries.Select(e => e.Score));
        Assert.Null(rest.Next);
        Assert.Equal([1, 2, 3, 3], _store.ReadBoard(Solo).Entries.Select(e => e.Rank));
        Assert.Throws<ArgumentException>(() => _store.ReadBoard(Band, 1, page.Next));
    }

    [Fact]
    public void BandIdentityIgnoresOrderAndPartsButPreservesGuestCountAndOriginalAssignments()
    {
        var easy = Guitar with { Difficulty = Difficulty.Easy };
        _store.Record(Request("Alice", "Bob", null), Assessment(100, 200, 3));
        var improved = _store.Record(Request(null, "Bob", "Alice"), Assessment(190, 200, 3, 30, easy));
        _store.Record(Request("Alice", "Bob"), Assessment(110, 100, 2));
        _store.Record(Request("Alice", "Bob", null, null), Assessment(400, 500, 4));
        var board = _store.ReadBoard(Band);
        Assert.Equal([1, 1, 3], board.Entries.Select(e => e.Rank));
        var entry = board.Entries[0];
        Assert.True(improved.PersonalBest);
        Assert.Equal(220, entry.Score);
        Assert.Equal(200, entry.ExpertReferenceScore);
        Assert.Equal([null, "Bob", "Alice"], entry.Slots.Select(s => s.AccountId));
        Assert.Equal([easy, Guitar, Guitar], entry.Slots.Select(s => s.Part));
        Assert.Equal(30, entry.Slots[0].BandBonus);
        Assert.Empty(_store.ReadBoard(Solo).Entries);
    }

    [Fact]
    public void ExactRatiosBreakFloatingPointTiesWithoutOverflow()
    {
        var lower = new Result(1, "A", long.MaxValue, long.MaxValue);
        var higher = new Result(2, "B", long.MaxValue, long.MaxValue - 1);
        Assert.Equal([2L, 1L], Ranking.Rank([lower, higher]).Select(e => e.Result.Id));
        _store.Record(Request("A", null), Assessment(1, long.MaxValue, 2));
        _store.Record(Request("B", null), Assessment(1, long.MaxValue - 1, 2));
        Assert.Equal(["B", "A"], _store.ReadBoard(Band).Entries.Select(e => e.Slots[0].AccountId));
    }

    [Fact]
    public void SoloBoardsSeparateModePartDifficultyVocalSelectionAndSong()
    {
        Part[] parts =
        [
            Guitar, Guitar with { Mode = GameMode.ProKeys }, Guitar with { Instrument = Instrument.FiveFretBass },
            Guitar with { Difficulty = Difficulty.Hard },
            new(GameMode.Vocals, Instrument.Harmony, Difficulty.Expert, VocalChartSelection.Harm1),
            new(GameMode.Vocals, Instrument.Harmony, Difficulty.Expert, VocalChartSelection.Harm2)
        ];
        foreach (var part in parts)
        {
            _store.Record(Request("A"), Assessment(100, first: part));
        }
        foreach (var part in parts)
        {
            var entry = Assert.Single(_store.ReadBoard(Solo with { Solo = part }).Entries);
            Assert.Equal(part, Assert.Single(entry.Slots).Part);
        }
        Assert.Empty(_store.ReadBoard(Solo with { Song = new(TestApiFactory.UnknownSongHash) }).Entries);
    }

    [Fact]
    public void RetiringVocalPerformancesPreservesGuitarScoresAndOriginalReceipts()
    {
        var vocal = new Part(GameMode.Vocals, Instrument.Harmony, Difficulty.Expert, VocalChartSelection.Harm1);
        var guitar = _store.Record(Request("Alice"), Assessment(300));
        _store.Record(Request("Alice"), Assessment(400, first: vocal));
        var guitars = _store.Record(Request("Alice", "Bob"), Assessment(100, 200, 2));
        var mixed = Public([9], "Bob", "Alice");
        var previousBest = _store.Record(mixed, Assessment(200, 200, 2, first: vocal), [9]);
        Assert.True(previousBest.Standing!.HasReplay);
        var other = Request("Carol", null);
        Assert.Equal(2, _store.Record(other, Assessment(150, 200, 2)).Standing!.Rank);

        using (var db = new LeaderboardDatabase(_path).Open())
        using (var command = db.CreateCommand())
        {
            command.CommandText = """
                UPDATE submissions
                SET retired_after_id = (SELECT max(id) FROM submissions),
                    retired_at = CURRENT_TIMESTAMP, retirement_reason = 'Vocal scoring changed'
                WHERE rejection IS NULL AND retired_after_id IS NULL
                    AND id IN (SELECT submission_id FROM submission_slots WHERE vocal_selection IS NOT NULL)
                """;
            Assert.Equal(2, command.ExecuteNonQuery());
        }

        var reopened = new StandingsStore(_path);
        Assert.Empty(reopened.ReadBoard(new Board(Song, vocal)).Entries);
        Assert.Equal(guitar.SubmissionId, Assert.Single(reopened.ReadBoard(Solo).Entries).EntryId);
        Assert.Equal([150L, 100L], reopened.ReadBoard(Band).Entries.Select(e => e.Score));
        var summary = reopened.ReadSummary(new PersonalBoards("Alice", null, true));
        Assert.Equal([guitars.SubmissionId, guitar.SubmissionId], summary.Entries.Select(e => e.EntryId));
        Assert.Equal(2, summary.Entries[0].Rank);
        Assert.Equal(1, Assert.Single(reopened.ReadSummary(new PersonalBoards("Carol", null, true)).Entries).Rank);

        // The first new performance can beat the remaining best even at a lower score than the retired one.
        var current = reopened.Record(Request("Alice", "Bob"), Assessment(160, 200, 2, first: vocal));
        Assert.True(current.PersonalBest);
        Assert.Equal(1, current.Standing!.Rank);
        Assert.Equal(previousBest.SubmissionId, reopened.Find(mixed)!.Standing!.EntryId);
        Assert.False(reopened.Find(mixed)!.Standing!.HasReplay);
        Assert.Null(reopened.ReadReplay(previousBest.SubmissionId, true, _ => true));
        Assert.Equal(2, reopened.Find(other)!.Standing!.Rank);
        Assert.Throws<ReplayReuseException>(() => reopened.Find(new SubmissionIdentity(Guid.NewGuid(),
            Convert.FromHexString(mixed.ReplaySha256), new byte[32], mixed.Accounts)));
    }

    [Fact]
    public void RetriesBindExactBytesAndOrderedClaims()
    {
        var request = Request("A", null, "B");
        var assessment = Assessment(100, 200, 3);
        var decision = _store.Record(request, assessment);
        Assert.Equal(decision.SubmissionId, _store.Record(request, assessment).SubmissionId);
        SubmissionIdentity[] changes =
        [
            new(request.Key, SHA256.HashData([1, 2]), new byte[32], request.Accounts),
            new(request.Key, Convert.FromHexString(request.ReplaySha256), SHA256.HashData([3]), request.Accounts),
            new(request.Key, Convert.FromHexString(request.ReplaySha256), new byte[32], "B", null, "A"),
            new(request.Key, Convert.FromHexString(request.ReplaySha256), new byte[32], "A", null, null)
        ];
        foreach (var changed in changes)
        {
            Assert.Throws<SubmissionConflictException>(() => _store.Record(changed, assessment));
        }
        Assert.Throws<ArgumentException>(() => Request(null, null));
        Assert.Throws<ArgumentException>(() => Request("A", "A"));
    }

    [Fact]
    public void RejectionsAreDurableButUnresolvedAttemptsReceiveNoDecision()
    {
        var request = Request("Alice");
        var attempt = Assessment(500);
        Assert.Throws<InvalidOperationException>(() => _store.Record(request, attempt with
        {
            ReplayEligibility = new(EligibilityStatus.Indeterminate, [EligibilityReason.ParametersUnchecked])
        }));
        Assert.Throws<ArgumentException>(() => _store.Record(request, attempt with { CatalogManifestSha256 = null }));
        Assert.Throws<ArgumentException>(() => _store.Record(request, attempt with { ScoreVerified = false }));
        Assert.Throws<ArgumentException>(() => _store.Record(request, Assessment(100, 200, 2)));
        Assert.Throws<ArgumentException>(() => _store.Record(Request("A", null), Assessment(100, 0, 2)));
        Assert.Null(_store.Find(request));
        _store.Record(request, attempt with
        {
            ReplayEligibility = new(EligibilityStatus.Ineligible, [EligibilityReason.Bot])
        });
        var retry = new StandingsStore(_path).Find(request)!;
        Assert.Null(retry.Standing);
        Assert.Equal([EligibilityReason.Bot], retry.Reasons);
        Assert.Empty(_store.ReadBoard(Solo).Entries);
    }

    [Fact]
    public async Task ConcurrentRetriesProduceOneDecision()
    {
        var request = Request("Alice");
        var other = new StandingsStore(_path);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(i =>
            Task.Run(() => (i % 2 == 0 ? _store : other).Record(request, Assessment(100)),
                TestContext.Current.CancellationToken)));
        Assert.Single(results.Select(d => d.SubmissionId).Distinct());
    }

    [Fact]
    public async Task ConcurrentDifferentKeysCannotClaimTheSameReplay()
    {
        var digest = SHA256.HashData([4, 5, 6]);
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Task.Run(() =>
        {
            var identity = new SubmissionIdentity(Guid.NewGuid(), digest, new byte[32], $"player{i}");
            try
            {
                _store.Record(identity, Assessment(100));
                return true;
            }
            catch (ReplayReuseException)
            {
                return false;
            }
        }, TestContext.Current.CancellationToken)));
        Assert.Single(results, r => r);
        Assert.Single(_store.ReadBoard(Solo).Entries);
    }

    [Fact]
    public void PersonalSummaryRanksEachRosterOnItsBoardAndPreservesMembershipOnRetry()
    {
        var filter = new PersonalBoards("A", null, true);
        _store.Record(Request("A"), Assessment(100));
        _store.Record(Request("A", null), Assessment(150, 200, 2));
        _store.Record(Request("B", "A"), Assessment(100, 200, 2));
        _store.Record(Request("A", "B"), Assessment(90, 200, 2));
        _store.Record(Request("C", null), Assessment(200, 200, 2));
        _store.Record(Request("B"), Assessment(200));

        var page = _store.ReadSummary(filter, 1);
        Assert.Equal(3, Assert.Single(page.Entries).Rank);
        _store.Record(Request("A"), Assessment(300));
        var more = _store.ReadSummary(filter, 10, page.Next);
        Assert.Equal([150L, 100L], more.Entries.Select(entry => entry.Score));
        Assert.Equal([2, 2], more.Entries.Select(entry => entry.Rank));
        Assert.Equal(300, Assert.Single(_store.ReadSummary(filter with { IncludeBands = false }).Entries).Score);
        Assert.Empty(_store.ReadSummary(filter with { Song = new(TestApiFactory.UnknownSongHash) }).Entries);
        Assert.Empty(_store.ReadSummary(filter, available: _ => false).Entries);
        Assert.Throws<ArgumentException>(() => _store.ReadSummary(filter with { AccountId = "B" }, 10, page.Next));
    }

    [Fact]
    public void RejectsBandTotalsOutsideTheCurrentGamesSignedScoreRange()
    {
        var high = Assessment(int.MaxValue, 100, 2, 1);
        Assert.False(high.ScoreInRange);
        Assert.Throws<ArgumentException>(() => _store.Record(Request("A", "B"), high));
        Assert.True(Assessment(int.MaxValue, 100, 2).ScoreInRange);
        Assert.False((high with { CalculatedPlayerTotal = 2_273_140_500L }).ScoreInRange);
    }

    [Fact]
    public void HistoryQueryUsesCoveringIndex()
    {
        var receipt = _store.Record(Request("Alice", null), Assessment(150, 200, 2));
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + StandingsStore.HistorySql;
        command.Parameters.AddWithValue("$song", Song.Value);
        command.Parameters.AddWithValue("$receipt", DBNull.Value);
        command.Parameters.AddWithValue("$division", "band");
        command.Parameters.AddWithValue("$through", receipt.SubmissionId);
        using var plan = command.ExecuteReader();
        Assert.True(plan.Read());
        Assert.Contains("USING COVERING INDEX board_history", plan.GetString(3));
    }

    [Fact]
    public void DoesNotAdoptAnUnrelatedDatabase()
    {
        var other = Path.Combine(_root.FullName, "other.sqlite");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = other, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "CREATE TABLE existing(value TEXT)";
        command.ExecuteNonQuery();

        Assert.Throws<InvalidOperationException>(() => new StandingsStore(other));
        command.CommandText = "SELECT name FROM sqlite_schema";
        Assert.Equal("existing", command.ExecuteScalar());
        command.CommandText = "PRAGMA application_id";
        Assert.Equal(0L, command.ExecuteScalar());
    }

    [Fact]
    public void SlotWriteFailureRollsBackTheEntireDecision()
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = _path, Pooling = false }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER fail_second BEFORE INSERT ON submission_slots WHEN NEW.slot = 1
            BEGIN SELECT RAISE(ABORT, 'forced failure'); END;
            """;
        command.ExecuteNonQuery();
        var request = Request("A", "B");
        Assert.Throws<SqliteException>(() => _store.Record(request, Assessment(200, 200, 2)));
        Assert.Null(_store.Find(request));
        Assert.Empty(_store.ReadBoard(Band).Entries);
    }
}
