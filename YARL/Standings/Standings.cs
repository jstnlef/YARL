using System.Collections.Immutable;
using System.Security.Cryptography;
using YARG.Core;
using YARG.Core.Chart;
using YARL.Catalog;
using YARL.Verification;

namespace YARL.Standings;

// Stable across session renewals. The caller still needs live completion and consent before recording credit.
internal sealed class SubmissionIdentity
{
    public Guid Key { get; }
    public string Ruleset { get; }
    public string ReplaySha256 { get; }
    public string ScoringChartSha256 { get; }
    public ImmutableArray<string?> Accounts { get; }

    public SubmissionIdentity(Guid key, string ruleset, ReadOnlySpan<byte> replaySha256,
        ReadOnlySpan<byte> scoringChartSha256, params ImmutableArray<string?> accounts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleset);
        if (key == Guid.Empty || replaySha256.Length != SHA256.HashSizeInBytes ||
            scoringChartSha256.Length != SHA256.HashSizeInBytes || !ValidRoster(accounts))
        {
            throw new ArgumentException("A submission requires a key, replay and scoring chart digests and a valid roster.");
        }

        Key = key;
        Ruleset = ruleset;
        ReplaySha256 = Convert.ToHexStringLower(replaySha256);
        ScoringChartSha256 = Convert.ToHexStringLower(scoringChartSha256);
        Accounts = accounts;
    }

    internal static bool ValidRoster(IReadOnlyList<string?> accounts)
    {
        if (accounts.Count is < 1 or > 32)
        {
            return false;
        }
        var linked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var account in accounts)
        {
            if (account != null && (string.IsNullOrWhiteSpace(account) || !linked.Add(account)))
            {
                return false;
            }
        }
        return linked.Count > 0;
    }
}

internal sealed class ReplayReuseException() : Exception("Replay already submitted to this provider.");
internal sealed class SubmissionConflictException() : Exception("Submission key already used for a different request.");

internal readonly record struct Part(GameMode Mode, Instrument Instrument, Difficulty Difficulty,
    VocalChartSelection? VocalSelection = null);

internal readonly record struct Board(SongHash Song, string Ruleset, Part? Solo = null)
{
    public static Board From(PerformanceAssessment assessment)
    {
        Part? solo = assessment.Players is [var player]
            ? new(player.GameMode, player.Instrument, player.Difficulty, player.VocalSelection)
            : null;
        return new(assessment.SongHash, assessment.Validator.Ruleset, solo);
    }
}

internal sealed record StandingSlot(string? AccountId, Part Part, int Score, int BandBonus);

internal sealed record Standing(long EntryId, Board Board, int Rank, long Score, long? ExpertReferenceScore, StandingSlot[] Slots);

internal sealed record SubmissionDecision(long SubmissionId, Board Board, Standing? Standing, EligibilityReason[] Reasons)
{
    public bool PersonalBest => Standing?.EntryId == SubmissionId;
}

internal readonly record struct PersonalBoards(string AccountId, string Ruleset, SongHash? Song, bool IncludeBands);
internal sealed record PageCursor<T>(T Filter, long ThroughId, int Offset);
internal sealed record StandingsPage<T>(Standing[] Entries, PageCursor<T>? Next);
