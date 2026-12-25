using Microsoft.Data.Sqlite;

namespace YARL.Standings;

internal static class StandingsSchema
{
    private const int ApplicationId = 0x5941524C; // YARL

    public static void Initialize(SqliteConnection db)
    {
        using var command = db.CreateCommand();
        using var transaction = db.BeginTransaction();
        command.Transaction = transaction;
        command.CommandText = "PRAGMA application_id";
        var application = (long) command.ExecuteScalar()!;
        command.CommandText = "PRAGMA user_version";
        var version = (long) command.ExecuteScalar()!;
        if (application == 0 && version == 0)
        {
            command.CommandText = "SELECT 1 FROM sqlite_schema LIMIT 1";
            if (command.ExecuteScalar() != null)
            {
                throw new InvalidOperationException("Standings require a dedicated SQLite database.");
            }
            command.CommandText = CreateTables;
            command.ExecuteNonQuery();
        }
        else if (application != ApplicationId || version != 1)
        {
            throw new InvalidOperationException("Unrecognized standings database or unsupported schema version.");
        }
        transaction.Commit();
        command.Transaction = null;
        command.CommandText = "PRAGMA journal_mode = WAL";
        command.ExecuteNonQuery();
    }

    private static readonly string CreateTables = $"""
        CREATE TABLE submissions (
            id INTEGER PRIMARY KEY,
            request_key TEXT NOT NULL UNIQUE,
            replay_sha256 TEXT NOT NULL,
            submitted_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
            song_hash TEXT NOT NULL,
            ruleset TEXT NOT NULL,
            division TEXT NOT NULL,
            competitor TEXT NOT NULL,
            score INTEGER NOT NULL,
            reference INTEGER,
            rejection TEXT,
            manifest_sha256 TEXT NOT NULL,
            replay_version INTEGER NOT NULL,
            engine_version INTEGER NOT NULL,
            validator_build TEXT,
            core_build TEXT,
            CHECK (rejection IS NOT NULL OR (score >= 0 AND
                ((division = 'band' AND reference IS NOT NULL AND reference > 0)
                 OR (division <> 'band' AND reference IS NULL))))
        ) STRICT;

        CREATE TABLE submission_slots (
            submission_id INTEGER NOT NULL REFERENCES submissions(id),
            slot INTEGER NOT NULL,
            account_id TEXT,
            mode INTEGER NOT NULL,
            instrument INTEGER NOT NULL,
            difficulty INTEGER NOT NULL,
            vocal_selection INTEGER,
            score INTEGER NOT NULL,
            band_bonus INTEGER NOT NULL,
            PRIMARY KEY (submission_id, slot),
            UNIQUE (submission_id, account_id)
        ) STRICT;

        {CreateHistoryIndex}
        PRAGMA application_id = {ApplicationId};
        PRAGMA user_version = 1;
        """;

    // Include rejection so SQLite can cover the history query even with the partial predicate.
    internal const string CreateHistoryIndex = """
        CREATE INDEX board_history ON submissions
            (song_hash, ruleset, division, id, competitor, score, reference, rejection)
            WHERE rejection IS NULL;
        """;
}
