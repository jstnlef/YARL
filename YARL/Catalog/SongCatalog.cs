using Microsoft.Extensions.Options;
using YARG.Core.Chart;
using YARG.Core.Song;
using YARG.Core.Song.Cache;

namespace YARL.Catalog;

internal sealed class SongCatalog
{
    private readonly IReadOnlyDictionary<string, CatalogEntry> _songs;
    private readonly Lazy<SongCache?> _charts;

    public SongCatalog(IOptions<OfficialSongCatalogOptions> options)
    {
        _charts = new(() => Scan(options.Value.ChartDirectory));
        var songs = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);

        foreach (var song in options.Value.Songs)
        {
            if (!SongHash.TryParse(song.SongHash, out var songHash))
            {
                throw new InvalidOperationException($"Configured official song hash '{song.SongHash}' is not a valid SHA-1 hash.");
            }

            if (string.IsNullOrWhiteSpace(song.SourceFamily))
            {
                throw new InvalidOperationException($"Configured official song '{song.SongHash}' is missing a source family.");
            }

            var hash = HashWrapper.FromString(songHash.Value);
            var metadata = new SongMetadata(songHash, song.DisplayName, song.SourceFamily);
            songs.Add(songHash.Value, new CatalogEntry(metadata, () => LoadLocalChart(hash)));
        }

        var profiles = new HashSet<Guid>();
        foreach (var directory in options.Value.ReleaseDirectories)
        {
            var (profileId, entries) = OfficialRelease.Open(directory);
            if (!profiles.Add(profileId))
            {
                throw new InvalidDataException($"Multiple releases configured for profile {profileId}.");
            }
            foreach (var entry in entries)
                if (!songs.TryAdd(entry.Metadata.SongHash.Value, entry))
                    throw new InvalidDataException($"Duplicate official chart hash {entry.Metadata.SongHash}.");
        }

        _songs = songs;
    }

    public SongMetadata? Describe(SongHash hash) => Find(hash)?.Metadata;

    public CatalogEntry? Find(SongHash hash) => _songs.GetValueOrDefault(hash.Value);

    private static SongCache? Scan(string? directory)
    {
        if (!Directory.Exists(directory)) return null;

        var temp = Directory.CreateTempSubdirectory();
        try
        {
            return CacheHandler.RunScan(false, Path.Combine(temp.FullName, "cache.bin"),
                Path.Combine(temp.FullName, "bad.txt"), false, [Path.GetFullPath(directory)]);
        }
        finally
        {
            temp.Delete(true);
        }
    }

    private SongChart? LoadLocalChart(HashWrapper hash)
    {
        if (_charts.Value is not { } charts || !charts.Entries.TryGetValue(hash, out var matches) || matches.Count != 1)
            return null;

        return matches[0].LoadChart();
    }
}
