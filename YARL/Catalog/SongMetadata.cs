namespace YARL.Catalog;

internal sealed record ChartPin(string ScoringChartSha256, string ManifestSha256);

internal sealed record SongMetadata(
    SongHash SongHash,
    string? DisplayName,
    string SourceFamily)
{
    public ChartPin? Pin { get; init; }
    public string? Artist { get; init; }
    public Guid? ProfileId { get; init; }
    public Guid? ReleaseId { get; init; }
    public string? ReleaseTag { get; init; }
}
