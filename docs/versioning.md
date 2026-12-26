# Proposed leaderboard version policy

The local pilot accepts **replay 22, engine 10 and scoring chart v1** under `official-default-v1`. The ruleset name identifies a scoring policy in this prototype.

**Proposed policy.** Accept one version pair at a time, with a hard cutoff for new submissions and no historical backfill. Keep scores together while performances remain comparable. The team still needs to review how a cutoff affects attempts completed offline before an upgrade.

## Deciding what to change

| Change | Decision |
| --- | --- |
| HTTP contract | Keep additive fields in API v1. Reserve a new API major for a change that would break an existing client. Clients can still browse when their replay version is unsupported. |
| Scoring chart format | Provider API v1 requires ScoringChartIO v1. Regenerate the manifest if the canonical bytes change. A new encoding needs an explicit client and provider rollout. |
| Replay format or engine version | Review the pair together before deployment. A serialization change alone can leave standings intact. A reader that understands an old file does not establish that its score is comparable. |
| Validator or Core build | Record both builds for each assessment. Keep the ruleset for changes that preserve eligibility, points and references. Review scoring changes even when the engine number stays fixed. |
| Scoring or competition rules | Start a new ruleset when a change makes performances incomparable. Examples include a new multiplier, a materially different Expert bot strategy or a newly permitted scoring modifier. Preserve the previous board and its original results. A new ruleset does not reopen a replay that already has a final decision. |
| Catalog release | Keep the exact manifest and song hash used for verification. Review affected parts individually. An unrelated release edit leaves other standings alone. |
| BTrack encoding or interpretation | Compare both releases with the same Core build. Regenerate both sets of fingerprints after an encoding change. A new fingerprint alone cannot justify resetting a board. |

Use the song and competition rules to group performances. Keep transport versions, build identifiers and manifest digests out of board keys. A song-specific revision that changes scoring needs a separate comparison decision for that song. Leave carryover pending if the evidence is inconclusive.

## Review before a rollout

1. Record the candidate YARL and Core revisions, published artifact and activated catalog. Build releases from clean checkouts. Assembly build labels can omit revision information or identify the same commit for two different local edits.
2. Compare [fresh Unity recordings with Native AOT](../experiments/UnityValidation/README.md) on the candidate pair. Compare equivalent attempts against the previous baseline. Check eligibility, individual points, shared bonuses, missing references and the exact Expert totals. If a format changes, use fresh recordings from each build with the same inputs.
3. For chart or parser changes, [compare the played parts](btrack-audit.md) with their actual gameplay modes, difficulties and vocal selections. For bands, also compare every Expert reference part, including duplicates. The same played score can rank differently when the denominator changes.
4. Record the decision and retain the previous release for rollback. Preserve the original numerator and denominator for any credited band score. Never silently rescore historical results with a replacement validator.

The game build is useful diagnostic information when supplied by a client. Standard replays do not establish that build, who played, or when an account first became eligible. Keep those questions separate from version acceptance.

## Offline attempts and retries

These rules apply when ranked credit is enabled. The loopback pilot exercises them with trusted test recordings only.

- Before a first upload, compare the destination's advertised pair and ruleset with the attempt. Recheck at receipt. A compatible header alone cannot authorize a submission. Respect the provider's upload availability and the [original account claims](ranked-replay-eligibility.md#offline-play-and-ownership).
- If a queued attempt misses a cutoff, keep it local and explain the incompatibility. Never rewrite its header, redirect it to another provider or silently enter it under a new ruleset.
- For an authenticated retry of a completed submission, return the stored decision before applying today's version gate. Require identical request identity, replay bytes, scoring chart bytes and claims. A lost response during deployment must not change a credited result.
