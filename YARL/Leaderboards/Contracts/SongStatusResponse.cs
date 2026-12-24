namespace YARL.Leaderboards.Contracts;

public sealed record SongStatusResponse(
    bool IsOfficial,
    string? SourceFamily,
    bool SubmissionAllowed,
    string? ReasonCode,
    Guid? ProfileId = null,
    Guid? ReleaseId = null,
    string? ReleaseTag = null);
