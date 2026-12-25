using YARG.Core.Chart;

namespace YARL.Catalog;

// Local library entries have no release manifest.
internal sealed record CatalogEntry(SongMetadata Metadata, Func<SongChart?> LoadChart, ReleaseChart? Source = null)
{
    public string? ManifestSha256 => Source?.ManifestSha256;
}

internal sealed record SongMetadata(
    SongHash SongHash,
    string? DisplayName,
    string SourceFamily)
{
    public string? Artist { get; init; }
    public Guid? ProfileId { get; init; }
    public Guid? ReleaseId { get; init; }
    public string? ReleaseTag { get; init; }
}
