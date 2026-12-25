# YARL architecture review before Phase 1

**Archived proposal · 24 December 2026.** This review predates accounts, standings and worker isolation. See the [local pilot](../local-pilot.md) for current behavior.

Reviewed YARL `b3a7dc8` against YARG.Core `4abed90d`. The [pilot decisions](../ranked-replay-eligibility.md) stand independently of these proposals.

Keep one deployable YARL application through the trusted pilot. Give it two deep modules, **Catalog** and **Verification**, with a small HTTP and CLI host. Add **Standings** when the first score can be credited. The first extraction worth deploying separately is an isolated verifier for untrusted files. That has a concrete failure mode to contain even if traffic stays tiny.

## Where the design stands

Phase 0 proved that the game and the provider can agree on points. It also exposed three different meanings of “accepted.” A release operator can accept a chart, a verifier can accept the evidence in a file, and a provider can accept a claim for a particular competitor. The safest simplification is to let callers ask each question independently.

| Decision | Pressure in the current design | Proposed owner |
| --- | --- | --- |
| Can this destination accept a score now? | A client should still show an official chart and its standings during an upload suspension. | Host, combining provider availability with chart policy |
| Which chart did this performance use? | The answer depends on whether the server has a release export or a development library. Verification has to understand both storage arrangements. | Catalog |
| Can the performance be reproduced and compared? | Adding a gameplay mode requires coordinating default settings, completion checks, recorded playback and a separate Expert simulation. | Verification, with gameplay mechanics in Core |
| Who can claim it, and what changes on retry? | Offline play, guests and provider switching give one file several possible claim histories. The existing prototype can settle none of them. | Future Standings |

## How the pieces fit together

Today the release team and the player meet through a chart revision. The release team vouches for the source. The player supplies a recording that identifies a candidate chart. Only a server-controlled copy makes their results comparable. This is why the catalog has to serve both browsing and verification, even if uploads stay disabled.

A qualifying band request involves two different performances. The first asks what happened using the supplied inputs. The second asks how an Expert bot would score with those parts. An operator should be able to tell which evaluation failed. The first result belongs to the attempt, while the second can be shared across many attempts. Neither needs a database transaction or an account to run.

For the next iteration, group work by the decision that changes together. Keep release preparation and activation together under Catalog. Keep playback, reference calculation and the official assessment together under Verification. Keep wire contracts next to their HTTP consumers and release formats with the importer. This would let a future CLI check and an HTTP request use the same analysis without sharing HTTP error conventions. A change to a display response should never require a migration of trusted release artifacts.

### Host and provider contract

**Decision after review.** Preserve the existing submission flag as a conservative answer for older clients. Give newer clients a separate song eligibility signal so they can distinguish an unsupported song from a provider that has paused uploads. When both apply, explain the song restriction first. Waiting for uploads to resume cannot fix an unsupported song.

Treat capability settings as operator choices within the features available in this build. Reject an impossible claim at startup so the operator sees the mistake before a client queues work. When a public submission handler arrives, tie its registration and advertised availability to the same decision.

This is a destination check before sign-in. A positive answer cannot authorize a person, validate a performance or guarantee that the provider will still accept uploads when the request arrives. Private replay analysis must never enable the game's Submit action.

Keep multipart parsing in the HTTP handler. A request for analysis, a valid analysis reporting an ineligible performance, and an infrastructure failure need different client behavior. A chart missing from an official release merits operator attention. An unknown hash merits a local-only explanation. Retrying an identical malformed file helps neither. Settle a stable set of reasons and retry semantics before adding clients. Keep the website on the same read contract.

A custom provider is another destination the game can talk to. Its existence alone gives YARL no reason to load third-party implementations or to federate accounts. Keep the official policy local to this application.

### Catalog

Give callers two operations. **Describe** answers a cheap status inquiry. **Open for verification** returns a fresh playable chart and the exact revision evidence, or a reason it cannot. Both should use the same activated catalog snapshot. Keep the immutable release manifest as the seam between the release team and the running provider.

Move development scanning and ambiguous-match handling behind this interface. A local library is useful for experiments. Its contents must never silently replace a damaged official export. Keep the two sources explicit at startup and use the release path in acceptance tests. Return plain metadata to readers so no status consumer gains an implicit filesystem dependency.

A chart hash alone cannot distinguish an INI change that alters note interpretation. Test a release swap with unchanged chart bytes and changed parsing settings. An in-flight decision must remain explainable against one revision. Preserve startup checks and checks on use until there is evidence that immutable storage can replace the latter.

### Verification

Make the public operation **analyze one recording under one ruleset**. Give it a typed outcome that distinguishes an unreadable request, an unavailable dependency and a completed assessment. Keep transport responses, temporary file ownership and account claims outside the assessment. A later worker can accept a bounded upload reference and pinned revision across this same seam.

Three changes would remove the most duplicated knowledge.

1. **Decode once under limits.** The provider currently needs knowledge of binary header offsets to reject incompatible versions before allocation. Put bounded decoding beside the format reader in Core when that work is scheduled. YARL chooses accepted versions and budgets. Exercise declared counts and lengths before allocation, including nested data. An HTTP byte limit alone cannot bound simulation work.
2. **Resolve each slot once.** Capture the original mode, part, selection, difficulty and settings before simulation can mutate state. Derive the played slot and Expert target from that description. A left-handed six-fret conversion must still follow the player's recorded orientation during playback. The reference uses standard orientation. A HARM2 selection stays HARM2 even with one human microphone. Share the facts that identify a part and keep these deliberate differences explicit.
3. **Separate evidence from the verdict.** Compare per-slot points and bonuses even when errors cancel in the total. Keep the original header, simulated performance and optional reference distinguishable. Report why a reference is unavailable. A missing Expert part and a negative miss count demand different action. The [last library run](../phase-0.md) shows why two equal scores alone cannot clear a chart.

Keep Unity-specific input capture in YARG, deterministic chart and engine behavior in Core, and competition rules in YARL. Share engine construction in Core where the game and verifier really need identical behavior. Moving local SQLite history into Core would add a dependency without resolving any of these decisions.

### Expert reference and cost

Start with on-demand calculation. The earlier [32-player measurements](../../experiments/BandScoring/README.md#32-player-stress-test) justify measuring allocations and elapsed time under concurrency before sizing a public worker pool. They do not establish a production throughput target.

If repeated lineups dominate measured cost, cache only successful immutable reference values. Use the [reference identity](../ranked-replay-eligibility.md#band-comparison) plus a revision for the bot and validator behavior. Verify permutations reuse one result, duplicate parts survive sorting, and an INI or scoring revision forces a miss. A cache eviction must never rewrite a historical percentage. Keep the integer numerator and denominator with the credited performance.

### Publication and storage

The first durable operation should be **credit one authorized submission exactly once**. Keep replay verification outside the database transaction. Bind its result to the exact uploaded bytes and chart revision. In one transaction, establish retry identity, record the decision and update the competitor's best result if warranted. A retry after a lost response should return the original decision even if a newer personal best exists.

Separate retry identity from replay reuse. Two different accounts can possess the same file. A checksum can identify matching bytes without granting either person credit. Decide replay reuse, equal-score ties, history visibility and revocation policy before committing to uniqueness constraints. Pick a retention policy for raw replays separately from the evidence needed to explain a score.

A single database can initially serve both standings and personal summaries. Add a separate read model only when measured queries or publishing requirements justify the synchronization cost. Keep the person/profile split as a client attribution dependency. It need not dictate the catalog or verification interfaces.

## Order of changes

| Reviewable change | Evidence to preserve |
| --- | --- |
| Provider and song status semantics (decided). | A known song on a disabled provider still supports browsing. The client cannot submit it. |
| Move chart resolution behind Catalog. | Release tampering fails closed. An ambiguous local match stays unresolved. Status reads do not parse charts on demand. |
| Introduce the assessment outcome and slot description. | Preserve the Unity comparisons, the known coda regression, all current reason distinctions and mixed-difficulty reference equality. |
| Before accepting untrusted files, bound decoding and isolate simulation. | An oversized declaration, worker crash or timeout leaves the web host responsive and produces no credited score. |
| Once attribution policy is agreed, exercise one offline solo claim end to end. | Provider switching, an expired session and a lost response cannot award the attempt twice or to another account. Then apply the same checks to guests and linked bands. |

Keep these as separate changes. A folder shuffle, generic repository layer, message bus or separate deployment for every feature would make the pilot harder to evaluate without addressing its current failure cases.
