using System.Collections.Immutable;
using System.Security.Cryptography;
using YARG.Core;
using YARG.Core.Chart;
using YARL.Catalog;
using YARL.Verification;

namespace YARL.Standings;

// The caller authenticates every linked account and confirms live completion and consent.
// No session credentials or replay bytes belong in the submission history.
internal sealed class AuthorizedSubmission
{
    public Guid Key { get; }
    public string Ruleset { get; }
    public string ReplaySha256 { get; }
    public ImmutableArray<string?> Accounts { get; }

    public AuthorizedSubmission(Guid key, string ruleset, ReadOnlySpan<byte> replay, params ImmutableArray<string?> accounts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleset);
        if (key == Guid.Empty || replay.IsEmpty || accounts.Length is < 1 or > 32)
        {
            throw new ArgumentException("A submission requires a key, a replay and 1–32 slots.");
        }

        var linked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var account in accounts)
        {
            if (account != null && (string.IsNullOrWhiteSpace(account) || !linked.Add(account)))
            {
                throw new ArgumentException("Each linked account must have a distinct ID.");
            }
        }
        if (linked.Count == 0)
        {
            throw new ArgumentException("At least one participant must be linked.");
        }

        Key = key;
        Ruleset = ruleset;
        ReplaySha256 = Convert.ToHexStringLower(SHA256.HashData(replay));
        Accounts = accounts;
    }
}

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

internal sealed record Standing(long EntryId, int Rank, long Score, long? ExpertReferenceScore, StandingSlot[] Slots);

internal sealed record SubmissionDecision(long SubmissionId, Standing? Standing, EligibilityReason[] Reasons)
{
    public bool PersonalBest => Standing?.EntryId == SubmissionId;
}

internal sealed record BoardCursor(Board Board, long ThroughId, int Offset);
internal sealed record BoardPage(Standing[] Entries, BoardCursor? Next);
