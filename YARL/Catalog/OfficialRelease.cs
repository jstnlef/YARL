using System.Security.Cryptography;
using System.Text.Json;
using YARG.Core.Replays;
using YARG.Core.Song;

namespace YARL.Catalog;

internal sealed record LauncherProfile(string Type, Guid Uuid, SetlistMetadata Metadata, EmbeddedVersion Version);
internal sealed record SetlistMetadata(string Name, SongIdentity[] Songs);
internal sealed record SongIdentity(string Artist, string Title);
internal sealed record EmbeddedVersion(string Type, SetlistVersion Version);
internal sealed record SetlistVersion(Guid Uuid, string Tag);

internal sealed record CatalogChart(string SongHash, string ScoringChartSha256,
    string Artist, string Title);

internal sealed record OfficialRelease(int SchemaVersion, int ScoringChartVersion, Guid ProfileId, Guid ReleaseId, string Tag,
    string SourceFamily, string ProfileSha256, CatalogChart[] Songs)
{
    private static readonly string[] Charts = ["notes.mid", "notes.midi", "notes.chart"];

    internal static LauncherProfile ReadProfile(string file) => ParseProfile(File.ReadAllBytes(file));

    private static LauncherProfile ParseProfile(byte[] bytes)
    {
        var profile = JsonSerializer.Deserialize(bytes, CatalogJsonContext.Default.LauncherProfile);
        if (profile is not { Type: "setlist", Metadata.Songs.Length: > 0, Version: { Type: "embedded", Version: { } release } }
            || profile.Uuid == Guid.Empty || release.Uuid == Guid.Empty || string.IsNullOrWhiteSpace(release.Tag)
            || profile.Metadata.Songs.Any(s => s is null || string.IsNullOrWhiteSpace(s.Artist) || string.IsNullOrWhiteSpace(s.Title)))
        {
            throw new InvalidDataException("Expected a launcher setlist profile with an embedded release and song list.");
        }
        return profile;
    }

    // The operator supplies a trusted export. Launcher metadata checks completeness, never provenance.
    public static OfficialRelease Import(string profilePath, string family, string source, string destination)
    {
        if (family is not ("yarg" or "yargdlc" or "yarn"))
        {
            throw new InvalidDataException("Expected source family yarg, yargdlc or yarn.");
        }

        var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Directory.Exists(output) || File.Exists(output))
        {
            throw new IOException($"Destination already exists: {output}");
        }

        var profileBytes = File.ReadAllBytes(profilePath);
        var profile = ParseProfile(profileBytes);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false,
            MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint
        };
        var files = Directory.GetFiles(source, "song.ini", options);
        if (files.Length != profile.Metadata.Songs.Length)
        {
            throw new InvalidDataException($"Expected {profile.Metadata.Songs.Length} song folders, found {files.Length}.");
        }

        var staging = Directory.CreateDirectory(output + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var expected = profile.Metadata.Songs.ToList();
            var charts = new List<CatalogChart>();
            foreach (var ini in files)
            {
                var folder = Path.GetDirectoryName(ini)!;
                var candidates = Directory.EnumerateFiles(folder)
                    .Where(f => Charts.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)).ToArray();
                if (candidates.Length != 1 || File.GetAttributes(candidates[0]).HasFlag(FileAttributes.ReparsePoint))
                {
                    throw new InvalidDataException($"Expected exactly one unpacked chart in {folder}.");
                }

                var song = SongEntry.LoadChartOnly(folder);
                var hash = song.Hash.ToString().ToLowerInvariant();
                var identity = new SongIdentity(song.Artist.Original, song.Name.Original);
                if (!expected.Remove(identity))
                {
                    throw new InvalidDataException($"Unexpected song: {identity.Artist} - {identity.Title}.");
                }

                var chart = song.LoadChart() ?? throw new InvalidDataException($"Cannot load chart {hash}.");
                var bytes = ScoringChartIO.Serialize(chart);
                // Do not publish a pin the verifier cannot decode.
                _ = ScoringChartIO.Deserialize(bytes);
                charts.Add(new CatalogChart(hash, Convert.ToHexStringLower(SHA256.HashData(bytes)),
                    identity.Artist, identity.Title));
            }

            var version = profile.Version.Version;
            var release = new OfficialRelease(1, ScoringChartIO.Version, profile.Uuid, version.Uuid, version.Tag,
                family, Convert.ToHexStringLower(SHA256.HashData(profileBytes)),
                charts.OrderBy(c => c.SongHash, StringComparer.Ordinal).ToArray());
            File.WriteAllBytes(Path.Combine(staging.FullName, "catalog.json"),
                JsonSerializer.SerializeToUtf8Bytes(release, CatalogJsonContext.Default.OfficialRelease));
            // Run the same validation as server startup before making the directory visible.
            _ = Open(staging.FullName);
            Directory.Move(staging.FullName, output);
            return release;
        }
        finally
        {
            if (Directory.Exists(staging.FullName))
            {
                staging.Delete(true);
            }
        }
    }

    public static (Guid ProfileId, IReadOnlyList<SongMetadata> Entries) Open(string directory)
    {
        var root = Path.GetFullPath(directory);
        var manifest = File.ReadAllBytes(Path.Combine(root, "catalog.json"));
        var manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(manifest));
        var release = JsonSerializer.Deserialize(manifest, CatalogJsonContext.Default.OfficialRelease);
        if (release is not { SchemaVersion: 1, ScoringChartVersion: ScoringChartIO.Version,
                Songs.Length: > 0, SourceFamily: "yarg" or "yargdlc" or "yarn" }
            || !IsDigest(release.ProfileSha256) || release.ProfileId == Guid.Empty
            || release.ReleaseId == Guid.Empty || string.IsNullOrWhiteSpace(release.Tag))
        {
            throw new InvalidDataException($"Invalid catalog at {root}.");
        }

        var entries = new List<SongMetadata>(release.Songs.Length);
        var hashes = new HashSet<SongHash>();
        foreach (var chart in release.Songs)
        {
            if (chart is null || !SongHash.TryParse(chart.SongHash, out var hash) || !hashes.Add(hash) ||
                !IsDigest(chart.ScoringChartSha256) || string.IsNullOrWhiteSpace(chart.Artist) ||
                string.IsNullOrWhiteSpace(chart.Title))
            {
                throw new InvalidDataException($"Invalid or duplicate chart record in {root}.");
            }
            entries.Add(new SongMetadata(hash, chart.Title, release.SourceFamily)
            {
                ProfileId = release.ProfileId, ReleaseId = release.ReleaseId, ReleaseTag = release.Tag,
                Artist = chart.Artist, Pin = new ChartPin(chart.ScoringChartSha256, manifestSha256)
            });
        }
        return (release.ProfileId, entries);
    }

    private static bool IsDigest(string? value) =>
        value is { Length: 64 } && value.All(char.IsAsciiHexDigitLower);
}
