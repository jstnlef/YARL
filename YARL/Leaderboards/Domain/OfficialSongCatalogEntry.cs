namespace YARL.Leaderboards.Domain;

public sealed record OfficialSongCatalogEntry(
    SongHash SongHash,
    string? DisplayName,
    string SourceFamily)
{
    public string? Artist { get; init; }
    public Guid? ProfileId { get; init; }
    public Guid? ReleaseId { get; init; }
    public string? ReleaseTag { get; init; }
    internal Func<YARG.Core.Chart.SongChart>? LoadChart { get; init; }
}
