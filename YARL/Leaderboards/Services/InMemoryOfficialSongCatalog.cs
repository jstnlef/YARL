using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.Options;
using YARL.Leaderboards.Catalog;
using YARL.Leaderboards.Configuration;
using YARL.Leaderboards.Domain;

namespace YARL.Leaderboards.Services;

public sealed class InMemoryOfficialSongCatalog : IOfficialSongCatalog
{
    private readonly IReadOnlyDictionary<string, OfficialSongCatalogEntry> _songs;

    public InMemoryOfficialSongCatalog(IOptions<OfficialSongCatalogOptions> options)
    {
        var songs = new Dictionary<string, OfficialSongCatalogEntry>(StringComparer.OrdinalIgnoreCase);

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

            songs.Add(songHash.Value, new OfficialSongCatalogEntry(songHash, song.DisplayName, song.SourceFamily));
        }

        var profiles = new HashSet<Guid>();
        foreach (var directory in options.Value.ReleaseDirectories)
        {
            var entries = OfficialRelease.Open(directory).ToArray();
            if (!profiles.Add(entries[0].ProfileId!.Value))
                throw new InvalidDataException($"Multiple releases configured for profile {entries[0].ProfileId}.");
            foreach (var entry in entries)
                if (!songs.TryAdd(entry.SongHash.Value, entry))
                    throw new InvalidDataException($"Duplicate official chart hash {entry.SongHash}.");
        }

        _songs = songs;
    }

    public bool TryGetSong(SongHash songHash, [NotNullWhen(true)] out OfficialSongCatalogEntry? song) =>
        _songs.TryGetValue(songHash.Value, out song);
}
