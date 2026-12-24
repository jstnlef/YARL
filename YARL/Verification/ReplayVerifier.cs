using YARG.Core.Chart;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARL.Catalog;

namespace YARL.Verification;

internal sealed class ReplayVerifier(
    SongCatalog catalog,
    ILogger<ReplayVerifier> logger)
{
    internal const int MaxReplayBytes = 32 * 1024 * 1024;
    private static readonly ReplayReadOptions ReadOptions = new()
    {
        RequireCurrentVersions = true,
        SkipVisualPresets = true,
        Limits = new ReplayReadLimits
        {
            MaxFileBytes = MaxReplayBytes,
            MaxHeaderBytes = 1024 * 1024,
            MaxStringBytes = 1024 * 1024,
            MaxPlayers = 32,
            MaxPresetsPerType = 32,
            MaxPauses = 16_384,
            MaxInputs = 2_000_000,
        }
    };

    public (ReplayVerification? Result, string? Error) Verify(string path)
    {
        var (status, info, data) = ReplayIO.TryDeserialize(path, ReadOptions);
        if (status == ReplayReadResult.InvalidEngineVersion)
            return (null, "unsupported_engine_version");
        if (status is ReplayReadResult.InvalidVersion or ReplayReadResult.MetadataOnly)
            return (null, "unsupported_replay_version");
        if (status != ReplayReadResult.Valid)
            return (null, "invalid_replay");

        if (!SongHash.TryParse(info.SongChecksum.ToString(), out var hash) || catalog.Describe(hash) is null)
            return (null, "unofficial_song");
        if (data.PlayerCount < 1 || data.PlayerCount != info.Stats.Length ||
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
            if (catalog.OpenForVerification(hash) is not { } loadedChart)
                return (null, "chart_unavailable");
            chart = loadedChart;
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
