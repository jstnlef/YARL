using YARL.Verification;

namespace YARL.Api;

internal static class ReplayProblems
{
    public static IResult Invalid(RejectionReason reason) => reason switch
    {
        RejectionReason.RosterMismatch => ApiProblems.Error(403, "invalid_claims"),
        RejectionReason.ScoringChartMismatch => ApiProblems.Invalid("scoringChart", "scoring_chart_mismatch"),
        _ => ApiProblems.Invalid("replayFile", Code(reason))
    };

    private static string Code(RejectionReason value) => value switch
    {
        RejectionReason.UnsupportedEngineVersion => "unsupported_engine_version",
        RejectionReason.UnsupportedReplayVersion => "unsupported_replay_version",
        RejectionReason.InvalidReplay => "invalid_replay",
        RejectionReason.SongNotInCatalog => "not_in_official_catalog",
        RejectionReason.InvalidSpeed => "invalid_speed",
        RejectionReason.InvalidInputs => "invalid_inputs",
        RejectionReason.InvalidPause => "invalid_pause",
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };

    public static IResult Failure(VerificationFailure value) => value switch
    {
        VerificationFailure.WorkerBusy => ApiProblems.Error(503, "provider_unavailable", retryable: true),
        VerificationFailure.WorkerLimit => ApiProblems.Error(422, "verification_limit"),
        VerificationFailure.WorkerFailed => ApiProblems.Error(500, "verification_failed"),
        VerificationFailure.ChartUnavailable => ApiProblems.Error(503, "chart_unavailable", retryable: true),
        VerificationFailure.SimulationFailed => ApiProblems.Error(500, "simulation_failed"),
        VerificationFailure.ReferenceFailed => ApiProblems.Error(500, "reference_failed"),
        VerificationFailure.IncompleteSimulation => ApiProblems.Error(500, "incomplete_simulation"),
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}
