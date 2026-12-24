using System.Buffers.Binary;
using Microsoft.Extensions.Options;
using YARG.Core.Chart;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARL.Leaderboards.Configuration;
using YARL.Leaderboards.Contracts;
using YARL.Leaderboards.Domain;

namespace YARL.Leaderboards.Services;

internal sealed class ReplayVerifier(
    IOfficialSongCatalog catalog,
    IOptions<OfficialSongCatalogOptions> options,
    ILogger<ReplayVerifier> logger)
{
    private readonly Lazy<SongCache?> _charts = new(() => Scan(options.Value.ChartDirectory));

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

    public (ReplayVerification? Result, string? Error) Verify(string path)
    {
        // ReplayIO allocates the declared header before checking its checksum.
        using (var file = File.OpenRead(path))
        {
            // The first two header fields identify the format and scoring engine.
            // Reject incompatible files before Core attempts to decode version-specific data.
            const int headerOffset = 32;
            Span<byte> prefix = stackalloc byte[headerOffset + 2 * sizeof(int)];
            if (file.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false) != prefix.Length ||
                !prefix[..8].SequenceEqual("YAREPLAY"u8)) return (null, "invalid_replay");
            var headerSize = BinaryPrimitives.ReadInt32LittleEndian(prefix[28..]);
            if (headerSize < 2 * sizeof(int) || headerSize >= file.Length - headerOffset)
                return (null, "invalid_replay");
            var header = prefix[headerOffset..];
            if (BinaryPrimitives.ReadInt32LittleEndian(header) != ReplayIO.REPLAY_VERSIONS.CURRENT)
                return (null, "unsupported_replay_version");
            if (BinaryPrimitives.ReadInt32LittleEndian(header[sizeof(int)..]) != ReplayIO.ENGINE_VERSION)
                return (null, "unsupported_engine_version");
        }

        var (status, info, data) = ReplayIO.TryDeserialize(path, default);
        if (status is ReplayReadResult.InvalidVersion or ReplayReadResult.MetadataOnly)
            return (null, "unsupported_replay_version");
        if (status != ReplayReadResult.Valid)
            return (null, "invalid_replay");

        if (!SongHash.TryParse(info.SongChecksum.ToString(), out var hash) || !catalog.TryGetSong(hash, out var official))
            return (null, "unofficial_song");
        if (data.PlayerCount is < 1 or > 32 || data.PlayerCount != info.Stats.Length ||
            !double.IsFinite(info.ReplayLength) || info.ReplayLength is <= 0 or > 14400 ||
            !float.IsFinite(info.SongSpeed) || info.SongSpeed <= 0)
            return (null, "invalid_replay");

        foreach (var frame in data.Frames)
        {
            var speed = frame.EngineParameters.SongSpeed;
            if (!double.IsFinite(speed) || speed <= 0) return (null, "invalid_speed");
            var last = double.NegativeInfinity;
            foreach (var input in frame.Inputs)
            {
                if (!double.IsFinite(input.Time) || input.Time < last) return (null, "invalid_inputs");
                last = input.Time;
            }
        }

        if (info.Pauses.Any(p => !double.IsFinite(p.PauseTime) || !double.IsFinite(p.PauseLength) || p.PauseLength < 0))
            return (null, "invalid_pause");

        AnalysisResult[] results;
        RankedEligibility policy;
        SongChart chart;
        try
        {
            if (official.LoadChart is { } load)
            {
                chart = load();
            }
            else if (_charts.Value is { } charts && charts.Entries.TryGetValue(info.SongChecksum, out var matches)
                     && matches.Count == 1 && matches[0].LoadChart() is { } loadedChart)
            {
                chart = loadedChart;
            }
            else return (null, "chart_unavailable");
            // Evaluate the original parameters before simulation mutates engine state.
            policy = RankedEligibility.Evaluate(chart, info, data);
            results = ReplayAnalyzer.AnalyzeReplay(chart, info, data);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Cannot read catalog chart for {SongHash}", hash);
            return (null, "chart_unavailable");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning(ex, "Cannot simulate replay for {SongHash}", hash);
            return (null, "simulation_failed");
        }

        if (results.Length != data.PlayerCount) return (null, "incomplete_simulation");
        var players = new PlayerVerification[results.Length];
        long playerTotal = 0;
        long bandBonus = 0;
        for (var i = 0; i < results.Length; i++)
        {
            var result = results[i];
            var profile = data.Frames[i].Profile;
            var score = result.ResultStats.TotalScore;
            playerTotal += score;
            bandBonus += result.ResultStats.BandBonusScore;
            // Frame stats omit coda bonuses. The player summary includes them.
            var match = result.Passed && info.Stats[i].Score == score &&
                        result.OriginalStats.BandBonusScore == result.ResultStats.BandBonusScore;
            players[i] = new(i, profile.CurrentInstrument.ToString(), profile.GameMode.ToString(),
                profile.CurrentDifficulty.ToString(), info.Stats[i].Score, score,
                result.OriginalStats.BandBonusScore, result.ResultStats.BandBonusScore, match);
        }

        // YARG writes only individual scores to the header, then adds shared bonuses on the score screen.
        var verified = playerTotal == info.BandScore && players.All(p => p.StatsMatch);
        if (!verified) policy.Reject("score_or_stats_mismatch");
        var bandScore = playerTotal + bandBonus;
        long? reference = null;
        if (players.Length > 1 && policy.Passes)
        {
            try
            {
                reference = ExpertBandReference.Calculate(chart, info, data.Frames);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Cannot calculate Expert reference for {SongHash}", hash);
            }
        }
        if (players.Length > 1 && policy.Passes && reference is null)
            policy.Unresolved("expert_reference_unavailable");

        return (new(hash.Value, info.ReplayVersion, info.EngineVersion, ReplayIO.ENGINE_VERSION,
            verified, info.BandScore, playerTotal, bandBonus, bandScore,
            reference, 100d * bandScore / reference,
            players, RankedEligibility.Ruleset, policy.Decision,
            policy.Decision == "ineligible" ? "ineligible" : "indeterminate",
            [.. policy.Reasons, "session_history_unavailable", "ownership_unverified"]), null);
    }
}
