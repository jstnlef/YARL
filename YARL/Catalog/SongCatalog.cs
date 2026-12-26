using Microsoft.Extensions.Options;

namespace YARL.Catalog;

internal sealed class SongCatalog
{
    private readonly IReadOnlyDictionary<string, SongMetadata> _songs;

    public SongCatalog(IOptions<OfficialSongCatalogOptions> options)
    {
        var songs = new Dictionary<string, SongMetadata>(StringComparer.OrdinalIgnoreCase);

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

            songs.Add(songHash.Value, new SongMetadata(songHash, song.DisplayName, song.SourceFamily));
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
            {
                if (!songs.TryAdd(entry.SongHash.Value, entry))
                {
                    throw new InvalidDataException($"Duplicate official chart hash {entry.SongHash}.");
                }
            }
        }

        _songs = songs;
    }

    public SongMetadata? Describe(SongHash hash) => _songs.GetValueOrDefault(hash.Value);

    public ChartPin? FindPin(SongHash hash) => Describe(hash)?.Pin;
}
