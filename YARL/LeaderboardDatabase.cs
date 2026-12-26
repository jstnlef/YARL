using System.Text.Json.Serialization;
using YARL.Verification;
using Microsoft.Data.Sqlite;
using YARL.Accounts;
using YARL.Standings;

namespace YARL;

internal sealed class LeaderboardDatabase
{
    private readonly string _connectionString;

    public LeaderboardDatabase(string path)
    {
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path),
            ForeignKeys = true,
            Pooling = false
        }.ToString();
        using var db = Open();
        Initialize(db);
    }

    public SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }

    private const int ApplicationId = 0x5941524C; // YARL

    private static void Initialize(SqliteConnection db)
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
                throw new InvalidOperationException("Leaderboards require a dedicated SQLite database.");
            }
            command.CommandText = $"""
                {AccountStore.CreateTables}
                {StandingsSchema.CreateTables}
                PRAGMA application_id = {ApplicationId};
                PRAGMA user_version = 2;
                """;
            command.ExecuteNonQuery();
        }
        else if (application != ApplicationId || version != 2)
        {
            throw new InvalidOperationException("Unrecognized leaderboard database or unsupported schema version.");
        }
        transaction.Commit();
        command.Transaction = null;
        command.CommandText = "PRAGMA journal_mode = WAL";
        command.ExecuteNonQuery();
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(long[]))]
[JsonSerializable(typeof(EligibilityReason[]))]
internal partial class DatabaseJsonContext : JsonSerializerContext;
