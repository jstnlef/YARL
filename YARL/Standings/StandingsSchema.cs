namespace YARL.Standings;

internal static class StandingsSchema
{
    internal const string CreateTables = """
        CREATE TABLE submissions (
            id INTEGER PRIMARY KEY,
            request_key TEXT NOT NULL UNIQUE,
            replay_sha256 TEXT NOT NULL UNIQUE,
            publish_replay INTEGER NOT NULL DEFAULT 0,
            scoring_chart_sha256 TEXT NOT NULL,
            submitted_at TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
            song_hash TEXT NOT NULL,
            game_version TEXT,
            retired_after_id INTEGER,
            retired_at TEXT,
            retirement_reason TEXT,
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
            CHECK ((retired_after_id IS NULL AND retired_at IS NULL AND retirement_reason IS NULL)
                OR (retired_after_id IS NOT NULL AND retired_after_id >= id AND retired_at IS NOT NULL
                    AND retirement_reason IS NOT NULL AND length(trim(retirement_reason)) > 0 AND rejection IS NULL)),
            CHECK (rejection IS NOT NULL OR (score >= 0 AND
                ((division = 'band' AND reference IS NOT NULL AND reference > 0)
                 OR (division <> 'band' AND reference IS NULL))))
        ) STRICT;

        CREATE INDEX competitor_history ON submissions (song_hash, division, competitor)
            WHERE rejection IS NULL AND retired_after_id IS NULL;

        CREATE TABLE published_replays (
            submission_id INTEGER PRIMARY KEY REFERENCES submissions(id),
            recording BLOB NOT NULL
        ) STRICT;

        CREATE TRIGGER withdraw_retired_replay AFTER UPDATE OF retired_after_id ON submissions
        WHEN NEW.retired_after_id IS NOT NULL
        BEGIN
            DELETE FROM published_replays WHERE submission_id = NEW.id;
        END;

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

        CREATE INDEX account_history ON submission_slots(account_id, submission_id)
            WHERE account_id IS NOT NULL;

        """ + CreateHistoryIndex;

    // Include rejection so SQLite can cover the history query even with the partial predicate.
    internal const string CreateHistoryIndex = """
        CREATE INDEX board_history ON submissions
            (song_hash, division, id, competitor, score, reference, rejection, retired_after_id)
            WHERE rejection IS NULL;
        """;
}
