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
            var entries = OfficialRelease.Open(directory).ToArray();
            if (!profiles.Add(entries[0].Metadata.ProfileId!.Value))
                throw new InvalidDataException($"Multiple releases configured for profile {entries[0].Metadata.ProfileId}.");
            foreach (var entry in entries)
                if (!songs.TryAdd(entry.Metadata.SongHash.Value, entry))
                    throw new InvalidDataException($"Duplicate official chart hash {entry.Metadata.SongHash}.");
        }

        _songs = songs;
    }

    public SongMetadata? Describe(SongHash hash) => _songs.GetValueOrDefault(hash.Value)?.Metadata;

    public SongChart? OpenForVerification(SongHash hash) => _songs.GetValueOrDefault(hash.Value)?.LoadChart();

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
