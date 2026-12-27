using Microsoft.Extensions.Options;
using YARL.Provider;
using YARL.Verification;

namespace YARL.Standings;

internal enum SubmissionError
{
    IdempotencyConflict,
    ReplayAlreadySubmitted,
    ScoreOutOfRange,
    EligibilityUnresolved
}

internal union SubmissionOutcome(SubmissionDecision, SubmissionError, RejectionReason, VerificationFailure);

internal sealed class RankedSubmission(StandingsStore standings, VerificationWorker verifier,
    IOptions<ProviderMetadataOptions> provider)
{
    // Only the trusted pilot calls this. Live completion and consent cannot be inferred from a replay.
    public async Task<SubmissionOutcome> Evaluate(SubmissionIdentity request, string path, CancellationToken token)
    {
        try
        {
            // A completed retry must survive changes to the replay reader and catalog.
            if (standings.Find(request) is { } previous)
            {
                return previous;
            }

            var outcome = await verifier.Verify(path, request.Accounts.Length, token);
            token.ThrowIfCancellationRequested();
            return outcome switch
            {
                RejectionReason reason => reason,
                VerificationFailure failure => failure,
                PerformanceAssessment assessment => Decide(request, assessment, path)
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

    private SubmissionOutcome Decide(SubmissionIdentity request, PerformanceAssessment assessment, string path)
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
        var replay = request.PublishReplay && provider.Value.Capabilities.SupportsReplayPublishing &&
                     assessment.ReplayEligibility.Status == EligibilityStatus.Eligible
            ? File.ReadAllBytes(path) : null;
        return standings.Record(request, assessment, replay);
    }
}
