using YARG.Core;
using YARG.Core.Chart;
using YARL.Catalog;

namespace YARL.Verification;

internal union VerificationOutcome(PerformanceAssessment, RejectionReason, VerificationFailure);

internal enum RejectionReason
{
    UnsupportedEngineVersion,
    UnsupportedReplayVersion,
    InvalidReplay,
    RosterMismatch,
    SongNotInCatalog,
    ScoringChartMismatch,
    InvalidSpeed,
    InvalidInputs,
    InvalidPause
}

internal enum VerificationFailure
{
    ChartUnavailable,
    SimulationFailed,
    IncompleteSimulation,
    ReferenceFailed,
    WorkerBusy,
    WorkerFailed,
    WorkerLimit
}

internal sealed record PerformanceAssessment(
    SongHash SongHash,
    string? CatalogManifestSha256,
    int ReplayVersion,
    int EngineVersion,
    ValidatorVersion Validator,
    bool ScoreVerified,
    int ReplayHeaderScore,
    long CalculatedPlayerTotal,
    long BandBonusScore,
    ExpertReference Reference,
    PlayerAssessment[] Players,
    EligibilityDecision ReplayEligibility)
{
    public long CalculatedBandScore => CalculatedPlayerTotal + BandBonusScore;
    // Current gameplay totals and replay headers are signed 32-bit scores.
    public bool ScoreInRange => CalculatedPlayerTotal is >= 0 and <= int.MaxValue &&
        CalculatedBandScore is >= 0 and <= int.MaxValue &&
        Players.All(p => p.CalculatedScore >= 0 && p.CalculatedBandBonus >= 0);
    public long? ExpertReferenceScore => Reference switch
    {
        ExpertScore score => score.Value,
        ReferenceFailure => null,
        NotApplicable => null
    };
    public double? NormalizedBandPercent => 100d * CalculatedBandScore / ExpertReferenceScore;

    // Standard replays cannot establish session history or account ownership.
    public EligibilityDecision Eligibility => new(
        ReplayEligibility.Status == EligibilityStatus.Ineligible
            ? EligibilityStatus.Ineligible : EligibilityStatus.Indeterminate,
        [.. ReplayEligibility.Reasons, EligibilityReason.SessionHistoryUnavailable, EligibilityReason.OwnershipUnverified]);
}

internal sealed record PlayerAssessment(
    int Slot,
    Instrument Instrument,
    GameMode GameMode,
    Difficulty Difficulty,
    int RecordedScore,
    int CalculatedScore,
    int RecordedBandBonus,
    int CalculatedBandBonus,
    bool StatsMatch,
    VocalChartSelection? VocalSelection);
