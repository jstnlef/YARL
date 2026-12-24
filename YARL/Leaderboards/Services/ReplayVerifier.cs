using System.Buffers.Binary;
using Microsoft.Extensions.Options;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Game;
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

        var reasons = new HashSet<string>();
        if (info.SongSpeed != 1) reasons.Add("nonstandard_speed");
        var uncheckedParameters = false;
        for (var i = 0; i < data.PlayerCount; i++)
        {
            var frame = data.Frames[i];
            var speed = frame.EngineParameters.SongSpeed;
            if (!double.IsFinite(speed) || speed <= 0) return (null, "invalid_speed");
            if (speed != 1) reasons.Add("nonstandard_speed");
            if (frame.Profile.CurrentModifiers != 0) reasons.Add("modifiers");
            if (frame.Profile.IsBot) reasons.Add("bot");
            if (info.Stats[i].IsReplayPlayer) reasons.Add("replay_player");
            if (frame.Profile.EnginePreset != EnginePreset.Default.Id) reasons.Add("nondefault_preset");
            if (speed == 1)
            {
                switch (MatchesDefault(frame))
                {
                    case false: reasons.Add("nondefault_parameters"); break;
                    case null: uncheckedParameters = true; break;
                }
            }

            var last = double.NegativeInfinity;
            foreach (var input in frame.Inputs)
            {
                if (!double.IsFinite(input.Time) || input.Time < last) return (null, "invalid_inputs");
                last = input.Time;
            }
        }

        AnalysisResult[] results;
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
        if (!verified) reasons.Add("score_or_stats_mismatch");
        var bandScore = playerTotal + bandBonus;
        long? reference = null;
        if (players.Length > 1 && reasons.Count == 0 && !uncheckedParameters)
        {
            try
            {
                reference = ExpertBandReference.Calculate(chart, data.Frames);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Cannot calculate Expert reference for {SongHash}", hash);
            }
        }
        var eligibility = reasons.Count == 0 ? "indeterminate" : "ineligible";
        if (uncheckedParameters) reasons.Add("parameters_unchecked");
        if (players.Length > 1 && reasons.Count == 0 && reference is null)
            reasons.Add("expert_reference_unavailable");
        reasons.Add("session_history_unavailable");
        reasons.Add("ownership_unverified");
        return (new(hash.Value, info.ReplayVersion, info.EngineVersion, ReplayIO.ENGINE_VERSION,
            verified, info.BandScore, playerTotal, bandBonus, bandScore,
            reference, 100d * bandScore / reference,
            players, eligibility, [.. reasons]), null);
    }

    private static bool? MatchesDefault(ReplayFrame frame)
    {
        var expected = ExpertBandReference.DefaultParameters(frame.Profile);
        if (expected is null) return null;
        expected.SongSpeed = expected.HitWindow.Scale = 1;
        return Serialize(expected).AsSpan().SequenceEqual(Serialize(frame.EngineParameters));
    }

    private static byte[] Serialize(BaseEngineParameters parameters)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        parameters.Serialize(writer);
        return stream.ToArray();
    }
}
