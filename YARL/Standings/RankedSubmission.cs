using YARL.Verification;

namespace YARL.Standings;

internal enum SubmissionError
{
    IdempotencyConflict,
    ReplayAlreadySubmitted,
    ScoreOutOfRange,
    RulesetChanged,
    EligibilityUnresolved
}

internal union SubmissionOutcome(SubmissionDecision, SubmissionError, RejectionReason, VerificationFailure);

internal sealed class RankedSubmission(StandingsStore standings, VerificationWorker verifier, ValidatorVersion validator)
{
    // Only the trusted pilot calls this. Live completion and consent cannot be inferred from a replay.
    public async Task<SubmissionOutcome> Evaluate(SubmissionIdentity request, string path, CancellationToken token)
    {
        try
        {
            // A completed retry must survive changes to the ruleset, replay reader and catalog.
            if (standings.Find(request) is { } previous)
            {
                return previous;
            }
            if (request.Ruleset != validator.Ruleset)
            {
                return SubmissionError.RulesetChanged;
            }

            var outcome = await verifier.Verify(path, request.Accounts.Length, token);
            token.ThrowIfCancellationRequested();
            return outcome switch
            {
                RejectionReason reason => reason,
                VerificationFailure failure => failure,
                PerformanceAssessment assessment => Decide(request, assessment)
            };
        }
        catch (ReplayReuseException)
        {
            return SubmissionError.ReplayAlreadySubmitted;
        }
        catch (SubmissionConflictException)
        {
            // A concurrent submission can also win the key between Find and Record.
            return SubmissionError.IdempotencyConflict;
        }
    }

    private SubmissionOutcome Decide(SubmissionIdentity request, PerformanceAssessment assessment)
    {
        if (assessment.CatalogManifestSha256 == null)
        {
            return RejectionReason.SongNotInCatalog;
        }
        if (!assessment.ScoreInRange)
        {
            return SubmissionError.ScoreOutOfRange;
        }
        if (assessment.ReplayEligibility.Status == EligibilityStatus.Indeterminate)
        {
            return assessment.Reference.Value is ReferenceFailure.CalculationFailed or
                ReferenceFailure.BotMissed or ReferenceFailure.InvalidStats
                ? VerificationFailure.ReferenceFailed
                : SubmissionError.EligibilityUnresolved;
        }
        return standings.Record(request, assessment);
    }
}
