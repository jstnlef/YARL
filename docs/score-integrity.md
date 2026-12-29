# Score integrity and moderation

**Proposal for team review.** These measures would apply to YARL. They introduce no requirements for other providers or changes to the [v1 API](provider-api.md).

## What the pilot can establish

YARL can establish that the recorded inputs produce the submitted score on a trusted chart under the [pilot rules](ranked-replay-eligibility.md). It authenticates the accounts claiming credit and prevents a second submission from claiming the same replay file after a decision.

It cannot establish who performed those inputs, whether a human produced them or whether the recording captures the entire live session. In particular, **the first person to upload a recording may not be the person who played it**. An offline player could submit days after sharing a replay with a friend.

Keep automatic rejection for verifiable rule violations. Use the following proposals, in order, to investigate other cases. Preserve offline play, guest participation and support for different controllers throughout.

## 1. Detect reused gameplay inputs

Compare performances even when their replay files differ. Compute a fingerprint for each scoring slot from its ordered, timestamped gameplay inputs. Exclude names, account IDs, upload times and other information unrelated to play. Version the fingerprint so a change in input representation cannot silently change what counts as a match.

Start with exact matches on comparable chart parts, gameplay modes and difficulties. Compare slots across solo and band submissions, including bands with repeated instruments. A matching guitar part can be worth reviewing even when the rest of the band differs.

Keep the [existing retry and duplicate rules](provider-api.md#decisions-and-retries). A retry belongs to the same submission and should never generate another report. A fingerprint match between different submissions should flag both for comparison. Short or sparse parts can match by coincidence. Upload order alone cannot resolve ownership.

Before surfacing flags, measure how often unrelated performances match by instrument and part length. Include legitimate duplicate lineups, shared guest performances and offline uploads in the evaluation.

## 2. Let players report scores and moderators correct standings

Give players a way to report a specific entry with a reason and supporting context. Keep the report tied to the performance even if a new personal best replaces it. Reviewers should see the original verification result, relevant comparisons and any previous decisions. A report alone should leave the standings unchanged.

Moderators should be able to dismiss a report, invalidate a performance, restore it on appeal or suspend an account. Record who acted, when, why and which evidence informed the decision. Give affected players an explanation and a way to appeal. Treat account sanctions separately from removing a band result. One disputed slot does not establish misconduct by every band member.

For example, if a player's 120,000-point best is invalidated and their previous eligible best was 115,000, restore the 115,000-point result and update affected ranks. Withdraw the invalidated replay from public downloads. Preserve the original submission receipt so a retry cannot undo moderation. Restoring a score must respect current publication permissions and the availability of the recording.

### Private evidence and public downloads

The pilot only retains recordings for [opted-in public personal bests](provider-api.md#replay-downloads). A moderator may have no recording to inspect once a score is replaced, or if the band included a guest.

Start with verification results and fingerprints. If reviews require private replay retention, agree on the purpose, access controls, retention period, deletion process and notice to players and guests before collecting copies. Keep that decision separate from permission to publish a replay. Limit access to assigned reviewers and audit access. Never treat the absence of a public replay as suspicious.

## 3. Flag unusual patterns for review

Evaluate timing distributions relative to notes, consistency across performances and similarities between accounts. Compare like performances and account for differences in instruments, calibration, controller polling and accessibility setups. A band exceeding 100% of its Expert reference is [an expected possibility](ranked-replay-eligibility.md#band-comparison).

Run proposed checks without affecting standings first. Measure false positives on legitimate performances, including expert players, and track how many flags reviewers can investigate. Keep a check only if reviewers can explain the signal and it helps resolve cases. Never suspend an account or remove a score solely on a statistical flag.

## 4. Revisit session recording if disputes warrant it

If reviewers repeatedly need facts missing from standard replays, revisit the [deferred ranked session recorder](history/ranked-session-recording.md). For example, the final roster might omit a bot that left halfway through a song. An initial roster, ordered changes to players and settings, pause and restart history, and a distinction between a manual save and normal completion would help resolve that case.

An optional server-issued session ID before play could associate an online attempt with accounts and a start time observed by YARL. It could not establish who operated the controllers. Requiring one would exclude offline performances. Keep offline submissions on the same boards and defer mandatory connectivity and invasive client monitoring.

## Decisions before public use

- Who can review reports, issue suspensions and hear appeals?
- What evidence is sufficient to invalidate a score or sanction an account, especially when ownership is disputed?
- How long should YARL retain fingerprints, case records and any private recordings, and what should players and guests be told before submission?
- Which recurring disputes would justify changing the replay format or adding an online session step?
