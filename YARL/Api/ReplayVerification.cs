using System.Text.Json.Serialization;
using YARL.Verification;

namespace YARL.Api;

public sealed record ReplayVerification(
    string SongHash,
    int ReplayVersion,
    int EngineVersion,
    int ValidatorEngineVersion,
    string? ValidatorBuild,
    string? CoreBuild,
    bool ScoreVerified,
    int ReplayHeaderScore,
    long CalculatedPlayerTotal,
    long BandBonusScore,
    long CalculatedBandScore,
    long? ExpertReferenceScore,
    double? NormalizedBandPercent,
    PlayerVerification[] Players,
    string Ruleset,
    string ReplayEligibility,
    string Eligibility,
    string[] Reasons)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CatalogManifestSha256 { get; init; }

    internal static ReplayVerification From(PerformanceAssessment assessment)
    {
        var eligibility = assessment.Eligibility;
        var validator = assessment.Validator;
        return new(assessment.SongHash.Value, assessment.ReplayVersion, assessment.EngineVersion,
            validator.EngineVersion, validator.Build, validator.CoreBuild,
            assessment.ScoreVerified, assessment.ReplayHeaderScore,
            assessment.CalculatedPlayerTotal, assessment.BandBonusScore, assessment.CalculatedBandScore,
            assessment.ExpertReferenceScore, assessment.NormalizedBandPercent,
            assessment.Players.Select(p => new PlayerVerification(p.Slot, p.Instrument.ToString(),
                p.GameMode.ToString(), p.Difficulty.ToString(), p.RecordedScore, p.CalculatedScore,
                p.RecordedBandBonus, p.CalculatedBandBonus, p.StatsMatch)).ToArray(),
            validator.Ruleset, Code(assessment.ReplayEligibility.Status), Code(eligibility.Status),
            eligibility.Reasons.Select(Code).ToArray())
        {
            CatalogManifestSha256 = assessment.CatalogManifestSha256
        };
    }

    private static string Code(EligibilityStatus value) => value switch
    {
        EligibilityStatus.Eligible => "eligible",
        EligibilityStatus.Ineligible => "ineligible",
        EligibilityStatus.Indeterminate => "indeterminate",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    internal static string Code(EligibilityReason value) => value switch
    {
        EligibilityReason.NonstandardSpeed => "nonstandard_speed",
        EligibilityReason.ExcessivePauses => "excessive_pauses",
        EligibilityReason.Modifiers => "modifiers",
        EligibilityReason.Bot => "bot",
        EligibilityReason.ReplayPlayer => "replay_player",
        EligibilityReason.NondefaultPreset => "nondefault_preset",
        EligibilityReason.CustomRockMeter => "custom_rock_meter",
        EligibilityReason.ParametersUnchecked => "parameters_unchecked",
        EligibilityReason.NondefaultParameters => "nondefault_parameters",
        EligibilityReason.EmptyPart => "empty_part",
        EligibilityReason.IncompletePart => "incomplete_part",
        EligibilityReason.ScoreOrStatsMismatch => "score_or_stats_mismatch",
        EligibilityReason.ExpertReferenceUnavailable => "expert_reference_unavailable",
        EligibilityReason.SessionHistoryUnavailable => "session_history_unavailable",
        EligibilityReason.OwnershipUnverified => "ownership_unverified",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}

public sealed record PlayerVerification(
    int Slot,
    string Instrument,
    string GameMode,
    string Difficulty,
    int RecordedScore,
    int CalculatedScore,
    int RecordedBandBonus,
    int CalculatedBandBonus,
    bool StatsMatch);
