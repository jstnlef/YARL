using System.Security.Cryptography;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARL.Catalog;

namespace YARL.Verification;

internal sealed class ReplayVerifier(
    SongCatalog catalog,
    ValidatorVersion validator,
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

    public VerificationOutcome Verify(string path) => Verify(path, null, catalog.FindPin, validator, logger);

    internal static VerificationOutcome Verify(string path, int? expectedPlayers,
        Func<SongHash, ChartPin?> find, ValidatorVersion validator, ILogger logger)
    {
        var (status, info, data) = ReplayIO.TryDeserialize(path, ReadOptions);
        if (status != ReplayReadResult.Valid)
        {
            return status switch
            {
                ReplayReadResult.InvalidEngineVersion => RejectionReason.UnsupportedEngineVersion,
                ReplayReadResult.InvalidVersion or ReplayReadResult.MetadataOnly => RejectionReason.UnsupportedReplayVersion,
                _ => RejectionReason.InvalidReplay
            };
        }

        if (expectedPlayers.HasValue && data.PlayerCount != expectedPlayers.Value)
        {
            return RejectionReason.RosterMismatch;
        }

        if (!SongHash.TryParse(info.SongChecksum.ToString(), out var hash) || find(hash) is not { } entry)
        {
            return RejectionReason.SongNotInCatalog;
        }
        if (ValidateInput(info, data) is { } rejection)
        {
            return rejection;
        }

        byte[] bytes;
        try
        {
            bytes = File.ReadAllBytes(SubmissionFiles.ChartPath(path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Cannot read submitted scoring chart for {SongHash}", hash);
            return VerificationFailure.ChartUnavailable;
        }

        if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != entry.ScoringChartSha256)
        {
            return RejectionReason.ScoringChartMismatch;
        }

        AnalysisResult[] results;
        RankedEligibility policy;
        ReplayAnalyzer analyzer;
        try
        {
            // Unity captures the full chart before removing censored notes for gameplay.
            var chart = ScoringChartIO.Deserialize(bytes);
            if (info.CensorshipEnabled)
            {
                chart.ApplyCensorship();
            }
            analyzer = new ReplayAnalyzer(chart, info, data);
            // Evaluate the original parameters before simulation mutates engine state.
            policy = RankedEligibility.Evaluate(analyzer);
            results = analyzer.Analyze();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            logger.LogWarning(ex, "Cannot simulate replay for {SongHash}", hash);
            return VerificationFailure.SimulationFailed;
        }

        if (results.Length != data.PlayerCount)
        {
            return VerificationFailure.IncompleteSimulation;
        }

        var (players, playerTotal, bandBonus) = AssessPlayers(analyzer, results);
        var verified = playerTotal + bandBonus == info.BandScore && players.All(p => p.StatsMatch);
        if (!verified)
        {
            policy.Reject(EligibilityReason.ScoreOrStatsMismatch);
        }

        ExpertReference reference = new NotApplicable();
        if (players.Length > 1 && policy.Passes)
        {
            try
            {
                reference = ExpertBandReference.Calculate(analyzer);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                logger.LogWarning(ex, "Cannot calculate Expert reference for {SongHash}", hash);
                reference = ReferenceFailure.CalculationFailed;
            }
            if (reference is ReferenceFailure)
            {
                policy.Unresolved(EligibilityReason.ExpertReferenceUnavailable);
            }
        }

        return new PerformanceAssessment(hash, entry.ManifestSha256, info.ReplayVersion,
            info.EngineVersion, validator, verified, info.BandScore, playerTotal, bandBonus,
            reference, players, new EligibilityDecision(policy.Decision, [.. policy.Reasons]));
    }

    private static RejectionReason? ValidateInput(ReplayInfo info, ReplayData data)
    {
        if (data.PlayerCount < 1 || data.PlayerCount != info.Stats.Length ||
            !double.IsFinite(info.ReplayLength) || info.ReplayLength is <= 0 or > 14400 ||
            !float.IsFinite(info.SongSpeed) || info.SongSpeed <= 0)
        {
            return RejectionReason.InvalidReplay;
        }

        foreach (var frame in data.Frames)
        {
            var speed = frame.EngineParameters.SongSpeed;
            if (!double.IsFinite(speed) || speed <= 0)
            {
                return RejectionReason.InvalidSpeed;
            }
            var last = double.NegativeInfinity;
            foreach (var input in frame.Inputs)
            {
                if (!double.IsFinite(input.Time) || input.Time < last)
                {
                    return RejectionReason.InvalidInputs;
                }
                last = input.Time;
            }
        }

        if (info.Pauses.Any(p => !double.IsFinite(p.PauseTime) || !double.IsFinite(p.PauseLength) || p.PauseLength < 0))
        {
            return RejectionReason.InvalidPause;
        }

        return null;
    }

    private static (PlayerAssessment[] Players, long PlayerTotal, long BandBonus) AssessPlayers(
        ReplayAnalyzer analyzer, AnalysisResult[] results)
    {
        var info = analyzer.Info;
        var players = new PlayerAssessment[results.Length];
        long playerTotal = 0;
        long bandBonus = 0;
        for (var i = 0; i < results.Length; i++)
        {
            var result = results[i];
            var slot = analyzer.Slots[i];
            var score = result.ResultStats.TotalScore;
            playerTotal += score;
            bandBonus += result.ResultStats.BandBonusScore;
            // Frame stats omit coda bonuses. The player summary includes them.
            var match = result.Passed && info.Stats[i].Score == score &&
                        result.OriginalStats.BandBonusScore == result.ResultStats.BandBonusScore;
            players[i] = new(i, slot.Instrument, slot.Mode,
                slot.Difficulty, info.Stats[i].Score, score,
                result.OriginalStats.BandBonusScore, result.ResultStats.BandBonusScore, match,
                (slot as VocalReplaySlot)?.Session.EffectiveSelection);
        }

        return (players, playerTotal, bandBonus);
    }
}
