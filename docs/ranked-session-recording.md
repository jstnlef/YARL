# Ranked session recording

**Proposed design · Phase 0** · [Eligibility audit](ranked-replay-eligibility.md) · [Glossary](../GLOSSARY.md)

Record one **attempt** per song play, regardless of network availability or provider choice. Keep its gameplay evidence with the replay. A provider decides whether it will rank that attempt and whom it can credit.

Consider Alice playing guitar with a bot on drums. The bot leaves halfway through. Alice pauses, saves a replay, resumes and finishes. Today the final file can contain one guitar frame. Under this proposal both saves share one attempt ID, both preserve the original bot slot, and only the second reports completion. The official service can explain why the score is ineligible. Alice keeps both files and a custom provider can apply different rules.

## Three records with different lifetimes

| Record | Owner | Contents | Lifetime |
| --- | --- | --- | --- |
| Attempt recording | Unity captures, Core encodes and reads | Initial state, ordered changes, capture reason, final frame mapping and timing | Travels with the replay, including exports |
| Submission request | Client, separately for each provider | Exact final replay reference, provider-specific request ID, selected board kind, original slot claims and destination | Frozen at finalization for each opted-in destination. Retried independently |
| Decision | Provider | Resolved chart revision, ruleset, validator build, recomputed stats, eligibility findings and credited accounts | Retained according to that provider's policy |

A local attempt can yield zero or more snapshots, at most one final recording and zero or more submissions. A failed upload does not change the recording. Providers receiving the same file can correlate that attempt. Never reuse the attempt ID across songs or restarts. A score screen can say “Score verified · participation history unavailable” without erasing a local result.

## Capture lifecycle

| Trigger | Action | Invariant |
| --- | --- | --- |
| Gameplay setup succeeds | Allocate a random attempt ID. Copy the resolved starting slots, configuration and clocks before the first scoring update. | Do not retain mutable profile or preset references. Include bots and replay players. Exclude spectators sitting out. |
| Play, pause or resume | Record relevant changes in occurrence order. Pair each pause with its actual resume and rewind. | A resume rewind can move song time backward. Previously observed events survive it. |
| Manual save | Freeze a snapshot with the current event prefix and frame mapping. Continue the live recorder unchanged. | A snapshot may end paused and can never become a final recording through import. |
| Normal song end | After the last scoring update, freeze the event history, frame data, summaries and end clocks together. | Exactly one completed result. Duplicate callbacks reuse it. Saving or retrying cannot sample changed profiles. |
| Restart, quit, permanent failure or unload | Close the attempt as abandoned. A restart creates a new ID and empty history. | No ranked finalization. No requirement to write a new local file. A failure followed by resume stays in the original history. |
| Recorder gap, overflow or write failure | Mark evidence incomplete, keep local gameplay independent and never queue a partial file. | Do not silently discard older events or synthesize a clean finish. Retry a failed write from frozen data if available. |

Pause is a state within an attempt. Snapshot is a kind of output. Eligibility is a provider decision. These distinctions prevent a pause, local save or submission retry from starting another performance.

## Proposed replay extension

Use a versioned, length-delimited section after the existing frame-time array in the replay **payload**. This keeps evidence with the exact inputs it describes and under the existing payload checksum. A separate companion file could be lost when someone moves a replay. The cost of embedding is a replay format bump and older readers rejecting the new format. Use the next available version (22 at the audited revision), subject to coordination with Core. Keep engine and profile versions independent.

The following is a logical schema. The existing binary replay conventions apply. No JSON copy of the inputs or per-frame telemetry is needed.

| Field | Meaning |
| --- | --- |
| schemaVersion, attemptId, clientBuild | Evidence layout revision, random per-attempt identifier and reported game build. No persistent device identifier. |
| captureKind | Snapshot, Completed or Abandoned. A missing section means unavailable evidence. |
| coverage | Complete through this capture, or incomplete with a reason such as late start, missing event or capacity exceeded. A complete snapshot is still a snapshot. |
| start | Full song, practice, section start or playback. Initial effective speed, No Fail state, audio calibration, song offset and first clock sample. Record the actual failure setting applied to the engine, which may differ from the menu during replay-assisted play. Mixed live and replay play is represented by slot sources. |
| initialSlots | Ordered list of slots actually scoring at start. Preserve original order even after someone leaves. |
| changes | Ordered list of the events below. The list index defines order, including events at the same clock time. |
| capture | Clock sample, observed song length, end delay, terminal reason when applicable and slot-to-frame mapping for this specific save. |

Reuse the header's chart checksum, replay and engine versions, pause summaries, speed, length and per-player statistics. Reuse frame inputs, profile, engine parameter values, rock meter presets and vocal session details. Where values overlap, require consistency. Distinguish the start configuration from the final one.

### Slots and frame mapping

A slot describes an independent scoring position. Allocate a small integer once per attempt, never recycle it, and never infer identity from an array index, controller or name.

- Record source (live, bot or replay), chart instrument, gameplay mode, difficulty, resolved chart variant, effective modifier mask, engine preset ID, rock meter preset ID and the signed engine time offset applied to this slot. Preserve effective vocal selection and mic count where relevant. A microphone is not automatically a separate scoring position.
- Use the frame's existing serialized parameters for an unchanged slot. Record a change whenever the effective configuration changes, including changes under the same preset ID. In the pilot any such change disqualifies the run. Supporting mid-song configuration changes competitively would require enough parameter history to replay them.
- Each slot ever seen has exactly one capture mapping. Either reference the paired frame and summary at the same zero-based index, or give an omission reason such as bot or left before capture. Each frame and summary must be claimed exactly once. An unexplained missing active live frame prevents ranking.
- Compare source with the summary's replay flag and check the frame's resolved part, mode and difficulty. Account identity lives outside this mapping. A guest and a linked person can both occupy live slots.

### Example mapping after a dropout

| Slot | At start | Event | Manual snapshot before departure | Final capture |
| --- | --- | --- | --- | --- |
| 0 | Live bass | Leaves | Frame 0 | Omitted, left |
| 1 | Live guitar | Stays | Frame 1 | Frame 0 |
| 2 | Bot drums | Stays | Omitted, bot | Omitted, bot |

The guitar player's claim always refers to slot 1. Mapping by frame number would transfer the bass player's identity to the guitarist. The final solo request is rejected for both bot participation and roster change, even if the guitar inputs independently reproduce the score.

### Clocks and changes

Every start, change and capture has elapsed time from a monotonic clock, song time and input time in seconds. Elapsed time includes pauses and never decreases. Song and input time use the runner's coordinate systems and can be negative during lead-in. Record both at transitions, not on every update. Calibration is already reflected in stored input timestamps. Use the recorded engine offset to convert boundaries once, never to shift the input stream again.

| Change | Required detail |
| --- | --- |
| Slot joined or left | Full new slot or departing slot ID and cause. Rejoining uses a fresh ID. |
| Pause began or resumed | Pause ID, cause and actual rewind interval on resume. An ordinary automatic resume rewind is distinguishable from a manual seek. |
| Seek or practice transition | Previous and new position, cause and resulting mode. |
| Speed or No Fail changed | Effective new value. Record every transition, including a return to the original value. |
| Slot configuration changed | Slot ID, changed dimensions and resulting part, difficulty, mode, modifiers or preset IDs as applicable. Flag any effective engine parameter change. |
| Timing changed | Scope, changed audio, song or slot offset and resulting value. Distinguish auto-calibration from a fixed initial offset. |
| Failure or recovery | Affected slot or whole band, failure, revival or resume after failure. |
| Local score invalidated | Stable cause and affected scope. Keep the underlying events as well. Never serialize a localization key as the rule. |

Record transitions where gameplay applies them. Never reconstruct the list from the final active players or the final settings menu. Do not log cosmetics, controller identifiers, authentication material or provider account IDs. Existing replay names and cosmetics still travel with the file, so upload consent must cover the whole replay.

### Reading and compatibility

- Keep existing readers for old layouts. Report missing evidence as unavailable. Rewriting a legacy file must never manufacture a live attempt, even when the writer stamps a newer replay version.
- In the new layout use an explicit absent-section representation for non-live sources. Treat truncated sections, invalid lengths, invalid indices and contradictions as malformed. An unsupported schema can be skipped for local playback and reported as incompatible for ranking. Unknown evidence must never silently pass.
- Bound bytes, strings, slot and event counts before allocation. Cap elapsed time and simulation work against the selected chart. Validate finite numbers, event transitions, pause pairs, time discontinuities and complete consumption. Choose numeric limits from fixtures before freezing the codec. On recorder overflow preserve an incomplete marker outside the event budget.
- Keep existing input and score serialization intact. The new payload changes replay checksums. A checksum detects data inconsistency. It cannot establish authorship or prove truthful recording.

## Provider evaluation

Return score reproduction, eligibility and attribution separately. A missing account must not be reported as a score mismatch. Each finding carries a stable reason, optional slot and optional event index. Separate retryable service failures from gameplay decisions.

1. **Decode and resolve.** Check the layout and engine compatibility. Resolve the canonical chart, parsing configuration and chart endpoint from the provider catalog. Bound all subsequent work. An unsupported engine is Incompatible.
2. **Reconstruct participation.** Walk from the initial state through every event. Check the final mapping and header against that state. Reject contradictory data. Evaluate every participating slot, including those without frames.
3. **Check the requested competition.** Resolve preset parameters against approved definitions and use the actual gameplay mode with the chart part. Require the speed and modifier policy throughout. An observed forbidden event is Rejected even if a later event reversed it. Missing required facts yield Indeterminate unless a known violation already settles the result.
4. **Verify completion and score.** Require a full-song start and normal end. Compare capture clocks with the catalog endpoint, calibration and end delay using tested tolerances. Verify ordered inputs, run a deterministic simulation with the approved configuration and check recomputed totals. Do not derive completion from the last input, final hit or header score.
5. **Credit the result.** Verify provider-specific authority for the claimed slots and the selected board. Only Accepted performances with resolved attribution can change standings. Never treat successful decoding, simulation or possession of a file as proof of human play.

### Proposed official pilot

Start with a single live five-fret guitar slot on the guitar part, one approved Default preset and 100% speed. Reject bots, replay assistance, roster changes, practice, manual seeks, gameplay modifiers, changed gameplay settings and resume after failure. Require stable participation from start to finish. A keys performance on guitar belongs to a different category. Other supported presets can later use the same capture model.

Allow ordinary pauses and fixed calibration in the prototype. Record actual rewinds and local invalidations. Treat No Fail set before play as a separate policy decision from changing it mid-song. Until the provider chooses limits for rewinds and No Fail, return an explicit unresolved finding for affected runs. Never infer a final policy from the local score database.

For bands, allow multiple human players on the same instrument or chart part. This revises the May proposal’s unique-part rule. Preserve every slot, difficulty and input stream. Simulate the full lineup together so shared bonuses count exactly once. Duplicate instruments do not permit duplicate account claims or reuse of one replay frame for multiple slots. The loosest-preset classification still needs a preset ordering.

The candidate ranking formula divides the band score by the default Expert bot score for the same song revision, ruleset and lineup, expressed as an uncapped percentage. Preserve multiplicity when sorting the reference slots by instrument, mode and part. Two guitars and a bass require a different reference from one guitar and a bass. The reference always uses Expert, even when the live difficulties differ. This lookup key does not split the song board. See the [band scoring experiment](../experiments/BandScoring/README.md).

### Authenticated upload for official v1

Official v1 accepts offline starts. Require a prior provider account link for each person seeking credit. At attempt start, privately freeze each slot’s local person, stable provider account ID and opted-in destinations. Keep credentials outside the recording and queue. An expired session can be renewed after play. Linking an account later cannot claim an earlier performance. A new recipient or changed roster requires new consent and must satisfy that provider’s start requirements. Do not retarget a queued result when somebody switches profiles or providers.

For each destination, persist one request ID per attempt and requested competition, the exact final file reference, its full-file digest and the original slot claims. Resolve credentials at send time for those same accounts. Retry with the same request ID and bytes. Return the prior decision on an identical retry. Reject reuse with a different file or different claims. The official service authenticates at upload and derives the solo account from the authenticated identity. The original claim must match. On expiry or account mismatch, hold the request until the original account authenticates. Respect revoked consent. Never credit other band slots solely on the uploader’s authority.

Keep ordinary imported replays analyzable. Only live completion creates an official submission. The queue supports both delayed first uploads and retries. Official v1 requires neither device signing nor advance server authorization. This trusts the client to preserve the original link. Authentication establishes who submitted the file and cannot prove who played it. Multiple providers can evaluate the same play independently.

### Official v1 band attribution

Fully linked bands and bands with guests compete on the same song board under the same scoring rules. At least one participating player must have a linked account at the start. An all-guest performance stays local.

Freeze each human slot as a distinct linked account or an anonymous guest for that provider at start. Validate every slot and include all contributions and shared bonuses in the band score. Show guests by count. Only linked participants receive personal band history. No slot earns a solo rank from band play.

Identify the competitor on that board by the sorted set of provider account IDs plus the guest count. Preserve the actual slot assignments for each attempt. Alice and Bob with one guest compete for the same best score even if they swap parts or bring a different guest next time. Adding a second guest or replacing the guest with a linked player creates a different competitor on the same board.

Require authorization for every linked slot. If an account needs to sign in again, hold the whole submission. Never silently convert that slot to a guest or let a guest claim credit later.

## Integration and acceptance tests

Unity owns observation. Start after gameplay slots and presets resolve, before the first scoring input. Hook participation changes, actual speed and timing setters, pause and rewind completion, practice transitions, fail/revive paths and score invalidation. Route the pause menu and normal end through distinct capture kinds. Preserve the existing no-save behavior for inhibited runs.

Core owns immutable records, lifecycle checks, binary reading and writing, plus deterministic score reproduction. YARL owns catalog and ruleset resolution, account binding, retry handling and publication. Implement the recorder and these tests in memory before choosing byte tags or bumping the format.

| Scenario | Expected result |
| --- | --- |
| Manual save while paused, resume, finish | Same attempt ID, immutable first snapshot and a distinct completed capture. Only the final one can qualify. |
| Restart after a failed run | New ID and empty history. Prior attempt cannot later complete. |
| Bot leaves or replay player drops out | Original source remains visible. No solo credit despite one final frame. |
| Speed 100% → 125% → 100% | Both changes retained. Reject for official speed policy. |
| Ordinary pause rewind versus practice seek | Preserve the different causes and actual interval. Apply separate rules. |
| Keys and guitar play the same part | Distinct solo categories. In a band, preserve both slots, modes and input streams. |
| Two guitarists and a bassist | Count all three slots. Use the two-guitar, one-bass Expert reference regardless of slot order. |
| Legacy inputs reserialized by current writer | No live evidence created. Analysis remains available. |
| Duplicate frame reference, impossible resume or missing final frame | Reject contradictions. Report coverage gaps separately. |
| Capacity exceeded or interrupted capture | No automatic rank. Keep ordinary local play available. |
| Provider A accepts while B is offline | Retry only B under its original authorization. Never double-credit A. |
| Linked at start, offline at finish, token expired | Persist the completed submission and renew authentication as the original account before uploading. |
| First account link after solo play or a manual import | Keep local analysis available. Create no official submission. |
| One linked player and three guests versus four linked players | Both compete on the same song board. Include all four slots in each score. Credit only linked participants with band history. |
| All guests or one account claimed twice | Keep the local result. Award no official rank. |
| Same linked players swap parts and bring a different guest | Same competitor if guest count is unchanged. Preserve the new slot mapping. |
| One linked band member needs to authenticate again | Hold the original roster until authorized. Do not resubmit with an extra guest. |
| Account changes before retry | Hold the original claim for reauthorization. Never award it to the new account. |
| Current official chart with a coda and nonzero calibration | Check managed and native totals against fresh Unity results, including the final sustain and coda. |

### Source anchors

At YARG `e9417444f`, see `Assets/Script/Gameplay/GameManager.Loading.cs:290–319,462–519` for effective initial state, `GameManager.cs:435–453,498–519,576–595,705–729,919–979,1080–1150` for transitions and saves, and `Assets/Script/Gameplay/Player/BasePlayer.cs:406–419` for adjusted input timestamps. At Core `cc706de3`, see `YARG.Core/Replays/ReplayData.cs:33–102` for the payload, `ReplayIO.cs:31–49,235–263` for version and checksum boundaries, and `ReplayFrame.cs:131–156` for the existing slot data. The [audit](ranked-replay-eligibility.md) covers the remaining evidence and the Discord policy discussion.
