using System.Security.Cryptography;
using System.Text.Json;
using YARG.Core.Chart;
using YARG.Core.Song;

namespace YARL.Catalog;

internal sealed record LauncherProfile(string Type, Guid Uuid, SetlistMetadata Metadata, EmbeddedVersion Version);
internal sealed record SetlistMetadata(string Name, SongIdentity[] Songs);
internal sealed record SongIdentity(string Artist, string Title);
internal sealed record EmbeddedVersion(string Type, SetlistVersion Version);
internal sealed record SetlistVersion(Guid Uuid, string Tag);

internal sealed record CatalogChart(string SongHash, string FileName, string ChartSha256, string IniSha256,
    string Artist, string Title);

internal sealed record OfficialRelease(int SchemaVersion, Guid ProfileId, Guid ReleaseId, string Tag,
    string SourceFamily, string ProfileSha256, CatalogChart[] Songs)
{
    private static readonly string[] Charts = ["notes.mid", "notes.midi", "notes.chart"];

    internal static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    internal static LauncherProfile ReadProfile(string file)
    {
        var profile = JsonSerializer.Deserialize(File.ReadAllBytes(file), CatalogJsonContext.Default.LauncherProfile);
        if (profile is not { Type: "setlist", Metadata.Songs.Length: > 0, Version: { Type: "embedded", Version: { } release } }
            || profile.Uuid == Guid.Empty || release.Uuid == Guid.Empty || string.IsNullOrWhiteSpace(release.Tag)
            || profile.Metadata.Songs.Any(s => s is null || string.IsNullOrWhiteSpace(s.Artist) || string.IsNullOrWhiteSpace(s.Title)))
            throw new InvalidDataException("Expected a launcher setlist profile with an embedded release and song list.");
        return profile;
    }

    // The operator supplies a trusted export. Launcher metadata checks completeness, never provenance.
    public static OfficialRelease Import(string profilePath, string family, string source, string destination)
    {
        if (family is not ("yarg" or "yargdlc" or "yarn"))
            throw new InvalidDataException("Expected source family yarg, yargdlc or yarn.");

        var output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        if (Directory.Exists(output) || File.Exists(output))
            throw new IOException($"Destination already exists: {output}");

        var profile = ReadProfile(profilePath);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false,
            MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = FileAttributes.ReparsePoint
        };
        var files = Directory.GetFiles(source, "song.ini", options);
        if (files.Length != profile.Metadata.Songs.Length)
            throw new InvalidDataException($"Expected {profile.Metadata.Songs.Length} song folders, found {files.Length}.");

        var staging = Directory.CreateDirectory(output + ".tmp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var charts = new List<CatalogChart>();
            foreach (var ini in files)
            {
                var folder = Path.GetDirectoryName(ini)!;
                var candidates = Directory.EnumerateFiles(folder)
                    .Where(f => Charts.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase)).ToArray();
                if (candidates.Length != 1 || File.GetAttributes(candidates[0]).HasFlag(FileAttributes.ReparsePoint))
                    throw new InvalidDataException($"Expected exactly one unpacked chart in {folder}.");

                var pending = staging.CreateSubdirectory("pending").FullName;
                var fileName = Path.GetFileName(candidates[0]).ToLowerInvariant();
                File.Copy(ini, Path.Combine(pending, "song.ini"));
                File.Copy(candidates[0], Path.Combine(pending, fileName));
                var song = SongEntry.LoadChartOnly(pending);
                var hash = song.Hash.ToString().ToLowerInvariant();
                var chart = new CatalogChart(hash, fileName, Digest(Path.Combine(pending, fileName)),
                    Digest(Path.Combine(pending, "song.ini")), song.Artist.Original, song.Name.Original);
                if (Directory.Exists(Path.Combine(staging.FullName, hash)))
                    throw new InvalidDataException($"Duplicate chart hash {hash}.");
                Directory.Move(pending, Path.Combine(staging.FullName, hash));
                charts.Add(chart);
            }

            var version = profile.Version.Version;
            var release = new OfficialRelease(1, profile.Uuid, version.Uuid, version.Tag, family, Digest(profilePath),
                charts.OrderBy(c => c.SongHash, StringComparer.Ordinal).ToArray());
            File.Copy(profilePath, Path.Combine(staging.FullName, "profile.json"));

            File.WriteAllBytes(Path.Combine(staging.FullName, "catalog.json"),
                JsonSerializer.SerializeToUtf8Bytes(release, CatalogJsonContext.Default.OfficialRelease));
            // Run the same validation as server startup before making the directory visible.
            _ = Open(staging.FullName);
            Directory.Move(staging.FullName, output);
            return release;
        }
        finally
        {
            if (Directory.Exists(staging.FullName)) staging.Delete(true);
        }
    }

    public static (Guid ProfileId, IReadOnlyList<CatalogEntry> Entries) Open(string directory)
    {
        var root = Path.GetFullPath(directory);
        var manifest = File.ReadAllBytes(Path.Combine(root, "catalog.json"));
        var manifestSha256 = Convert.ToHexStringLower(SHA256.HashData(manifest));
        var release = JsonSerializer.Deserialize(manifest, CatalogJsonContext.Default.OfficialRelease);
        if (release is not { SchemaVersion: 1, Songs.Length: > 0, SourceFamily: "yarg" or "yargdlc" or "yarn" }
            || release.ProfileId == Guid.Empty || release.ReleaseId == Guid.Empty || string.IsNullOrWhiteSpace(release.Tag))
            throw new InvalidDataException($"Invalid catalog at {root}.");

        var profilePath = Path.Combine(root, "profile.json");
        var profile = ReadProfile(profilePath);
        if (Digest(profilePath) != release.ProfileSha256 || release.ProfileId != profile.Uuid ||
            release.ReleaseId != profile.Version.Version.Uuid || release.Tag != profile.Version.Version.Tag ||
            release.Songs.Length != profile.Metadata.Songs.Length)
            throw new InvalidDataException($"Catalog does not match its launcher release in {root}.");

        var entries = new List<CatalogEntry>(release.Songs.Length);
        var expected = profile.Metadata.Songs.ToList();
        foreach (var chart in release.Songs)
        {
            if (chart is null || !SongHash.TryParse(chart.SongHash, out var hash) || !Charts.Contains(chart.FileName))
                throw new InvalidDataException($"Invalid chart record in {root}.");
            if (!expected.Remove(new SongIdentity(chart.Artist, chart.Title)))
                throw new InvalidDataException($"Unexpected song: {chart.Artist} - {chart.Title}.");
            var folder = Path.Combine(root, hash.Value);
            var source = new ReleaseChart(folder, chart, manifestSha256);
            _ = source.Load();
            var metadata = new SongMetadata(hash, chart.Title, release.SourceFamily)
            {
                ProfileId = release.ProfileId, ReleaseId = release.ReleaseId, ReleaseTag = release.Tag,
                Artist = chart.Artist
            };
            entries.Add(new CatalogEntry(metadata, source.Load, source));
        }
        return (release.ProfileId, entries);
    }
}

// Carries the chart and INI digests pinned at activation into the isolated verifier.
internal sealed record ReleaseChart(string Folder, CatalogChart Chart, string ManifestSha256)
{
    public SongChart Load()
    {
        if (OfficialRelease.Digest(Path.Combine(Folder, Chart.FileName)) != Chart.ChartSha256 ||
            OfficialRelease.Digest(Path.Combine(Folder, "song.ini")) != Chart.IniSha256)
        {
            throw new InvalidDataException($"Chart or metadata changed for {Chart.SongHash}.");
        }
        var song = SongEntry.LoadChartOnly(Folder);
        if (!string.Equals(song.Hash.ToString(), Chart.SongHash, StringComparison.OrdinalIgnoreCase)
            || song.Artist.Original != Chart.Artist || song.Name.Original != Chart.Title)
        {
            throw new InvalidDataException($"Catalog mismatch for {Chart.SongHash}.");
        }
        return song.LoadChart() ?? throw new InvalidDataException($"Cannot load chart {Chart.SongHash}.");
    }
}
