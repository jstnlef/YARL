# Proposed leaderboard version policy

The local pilot accepts **replay 22, engine 10 and scoring chart v1**. YARL evaluates new uploads under the policy in effect when they arrive, including performances queued offline. A version cutoff applies to new uploads only. Existing scores stay ranked unless a release explicitly retires them. The pilot excludes historical backfill.

## Deciding what to change

| Change | Decision |
| --- | --- |
| HTTP contract | Keep additive fields in API v1. Reserve a new API major for a change that would break an existing client. Clients can still browse when their replay version is unsupported. |
| Scoring chart format | Provider API v1 requires ScoringChartIO v1. Regenerate the manifest if the canonical bytes change. A new encoding needs an explicit client and provider rollout. |
| Replay format or engine version | Review the pair together before deployment. A serialization change alone can leave standings intact. A reader that understands an old file does not establish that its score is comparable. |
| Validator or Core build | Record both builds for each assessment. Review scoring changes even when the engine number stays fixed. |
| Scoring or competition rules | Retire only performances that become incomparable. Consider changes to eligibility, shared bonuses and the Expert reference as well as individual scores. |
| Catalog release | Keep the exact manifest and song hash used for verification. Review affected parts individually. An unrelated release edit leaves other standings alone. |
| BTrack encoding or interpretation | Compare both releases with the same Core build. Regenerate both sets of fingerprints after an encoding change. A new fingerprint alone cannot justify resetting a board. |

Keep transport versions, build identifiers and manifest digests out of board keys. A song-specific revision that changes scoring needs a separate comparison decision for that song. Leave carryover pending if the evidence is inconclusive.

## Review before a rollout

1. Record the candidate YARL and Core revisions, published artifact and activated catalog. Build releases from clean checkouts. Assembly build labels can omit revision information or identify the same commit for two different local edits.
2. Compare [fresh Unity recordings with Native AOT](../experiments/UnityValidation/README.md) on the candidate pair. Compare equivalent attempts against the previous baseline. Check eligibility, individual points, shared bonuses, missing references and the exact Expert totals. If a format changes, use fresh recordings from each build with the same inputs.
3. For chart or parser changes, [compare the played parts](btrack-audit.md) with their actual gameplay modes, difficulties and vocal selections. For bands, also compare every Expert reference part, including duplicates. The same played score can rank differently when the denominator changes.
4. Record the decision and retain the previous release for rollback. Preserve the original numerator and denominator for any credited band score. Never silently rescore historical results with a replacement validator.

The game build is useful diagnostic information when supplied by a client. Standard replays do not establish that build, who played, or when an account first became eligible. Keep those questions separate from version acceptance.

## Retiring scores

Apply a reviewed SQL update with the service stopped during deployment. Restarting invalidates old page cursors. Back up the database and preview the affected IDs before applying the update. Limit the selection to the affected releases, songs or parts as needed.

For example, if a change affects **all previous vocal scores**, retire each solo or band performance that included a vocal slot, including guests. Guitar-only performances remain ranked. A band with an earlier, unaffected best can return to that result.

```sql
UPDATE submissions
SET retired_after_id = (SELECT max(id) FROM submissions),
    retired_at = CURRENT_TIMESTAMP, retirement_reason = 'Vocal scoring changed'
WHERE rejection IS NULL AND retired_after_id IS NULL
    AND id IN (SELECT submission_id FROM submission_slots WHERE vocal_selection IS NOT NULL);
```

The last submission ID before deployment preserves the original ranks on retries, even for decisions made in the same second. Retired scores stay in history and their replay bytes remain reserved. Review the new upload policy separately. If older performances must be excluded, the server needs a reliable way to distinguish them, such as a new engine version for an incompatible scoring change.

## Offline attempts and retries

These rules apply when ranked credit is enabled. The loopback pilot exercises them with trusted test recordings only.

- Keep the original recording and scoring chart together. Respect the destination’s upload availability and [original account claims](ranked-replay-eligibility.md#offline-play-and-ownership). The server checks the versions in the replay before simulation.
- If a queued attempt misses a cutoff, keep it local and explain the incompatibility. Never rewrite its header or redirect it to another provider.
- For an authenticated retry of a completed submission, return the stored decision before applying today's version gate. Require identical request identity, replay bytes, scoring chart bytes and claims. A lost response during deployment must not change a credited result.
