using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace YARL.Accounts;

internal sealed record Account(string AccountId, string DisplayName);

internal sealed class Session(string token, DateTimeOffset expiresAt, Account account)
{
    public string Token { get; } = token;
    public DateTimeOffset ExpiresAt { get; } = expiresAt;
    public Account Account { get; } = account;
}

internal sealed class AccountStore(LeaderboardDatabase database, TimeProvider clock)
{
    internal const string CreateTables = """
        CREATE TABLE accounts (
            id TEXT PRIMARY KEY,
            username TEXT NOT NULL COLLATE NOCASE UNIQUE,
            password_hash TEXT NOT NULL,
            display_name TEXT NOT NULL
        ) STRICT;

        CREATE TABLE sessions (
            token_hash BLOB PRIMARY KEY,
            account_id TEXT NOT NULL REFERENCES accounts(id),
            expires_at INTEGER NOT NULL
        ) STRICT;
        CREATE INDEX session_expiry ON sessions (expires_at);
        """;

    private static readonly PasswordHasher<string> Hasher =
        new(Options.Create(new PasswordHasherOptions { IterationCount = 220_000 }));

    // Unknown usernames still pay the cost of a password verification.
    private readonly string _dummyHash = Hasher.HashPassword("", Guid.NewGuid().ToString());

    public Session? Register(string username, string password)
    {
        var account = new Account(Guid.NewGuid().ToString("N"), username);
        var hash = Hasher.HashPassword(account.AccountId, password);
        using var db = database.Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO accounts (id, username, password_hash, display_name)
            VALUES ($id, $username, $hash, $username)
            ON CONFLICT(username) DO NOTHING
            """;
        command.Parameters.AddWithValue("$id", account.AccountId);
        command.Parameters.AddWithValue("$username", username);
        command.Parameters.AddWithValue("$hash", hash);
        if (command.ExecuteNonQuery() == 0)
        {
            return null;
        }
        var session = IssueSession(transaction, account);
        transaction.Commit();
        return session;
    }

    public Session? Login(string username, string password)
    {
        using var db = database.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT id, display_name, password_hash FROM accounts WHERE username = $username";
        command.Parameters.AddWithValue("$username", username);
        Account? account = null;
        var hash = _dummyHash;
        using (var reader = command.ExecuteReader())
        {
            if (reader.Read())
            {
                account = new Account(reader.GetString(0), reader.GetString(1));
                hash = reader.GetString(2);
            }
        }

        var result = Hasher.VerifyHashedPassword(account?.AccountId ?? "", hash, password);
        if (result == PasswordVerificationResult.Failed || account == null)
        {
            return null;
        }

        using var transaction = db.BeginTransaction();
        var session = IssueSession(transaction, account);
        transaction.Commit();
        return session;
    }

    private Session IssueSession(SqliteTransaction transaction, Account account)
    {
        var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(now).AddDays(30);
        using var command = transaction.Connection!.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            DELETE FROM sessions WHERE expires_at <= $now;
            INSERT INTO sessions (token_hash, account_id, expires_at) VALUES ($hash, $id, $expiry);
            """;
        command.Parameters.AddWithValue("$now", now);
        command.Parameters.AddWithValue("$hash", Digest(token));
        command.Parameters.AddWithValue("$id", account.AccountId);
        command.Parameters.AddWithValue("$expiry", expiresAt.ToUnixTimeSeconds());
        command.ExecuteNonQuery();
        return new Session(token, expiresAt, account);
    }

    private static byte[] Digest(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));

    private const string ActiveSession = "token_hash = $hash AND expires_at > $now";
    private const string SessionOwner = "id = (SELECT account_id FROM sessions WHERE " + ActiveSession + ")";

    public Account? Authenticate(string token) =>
        QuerySession(token, "SELECT id, display_name FROM accounts WHERE " + SessionOwner);

    // Use the same database snapshot and expiry cutoff for the entire band.
    public string?[] SessionOwners(string?[] tokens)
    {
        using var db = database.Open();
        using var transaction = db.BeginTransaction(deferred: true);
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT account_id FROM sessions WHERE " + ActiveSession;
        command.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
        var hash = command.Parameters.Add("$hash", SqliteType.Blob);
        var owners = new string?[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            if (tokens[i] is { } token)
            {
                hash.Value = Digest(token);
                owners[i] = (string?) command.ExecuteScalar();
            }
        }
        transaction.Commit();
        return owners;
    }

    public Dictionary<string, Account> Lookup(IEnumerable<string> accountIds)
    {
        var ids = accountIds.Distinct(StringComparer.Ordinal).ToArray();
        var accounts = new Dictionary<string, Account>(StringComparer.Ordinal);
        if (ids.Length == 0)
        {
            return accounts;
        }
        using var db = database.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT id, display_name FROM accounts WHERE id IN (SELECT value FROM json_each($ids))";
        command.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(ids, DatabaseJsonContext.Default.StringArray));
        using var rows = command.ExecuteReader();
        while (rows.Read())
        {
            var account = new Account(rows.GetString(0), rows.GetString(1));
            accounts.Add(account.AccountId, account);
        }
        return accounts;
    }

    public Account? Update(string token, string displayName) =>
        QuerySession(token, "UPDATE accounts SET display_name = $name WHERE " + SessionOwner +
            " RETURNING id, display_name", displayName);

    private Account? QuerySession(string token, string sql, string? displayName = null)
    {
        using var db = database.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        BindSession(command, token);
        if (displayName != null)
        {
            command.Parameters.AddWithValue("$name", displayName);
        }
        using var reader = command.ExecuteReader();
        return reader.Read() ? new Account(reader.GetString(0), reader.GetString(1)) : null;
    }

    public bool Logout(string token)
    {
        using var db = database.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM sessions WHERE " + ActiveSession;
        BindSession(command, token);
        return command.ExecuteNonQuery() == 1;
    }

    private void BindSession(SqliteCommand command, string token)
    {
        command.Parameters.AddWithValue("$hash", Digest(token));
        command.Parameters.AddWithValue("$now", clock.GetUtcNow().ToUnixTimeSeconds());
    }
}
