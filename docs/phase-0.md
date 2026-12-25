# Phase 0 findings · 24 December 2026

Unity and a native YARL build agreed on all 17 synthetic performances. These tests establish score reproduction for the cases below. They leave completion, consent and ownership unresolved.

The baseline is YARL `b3a7dc8` with YARG.Core `4abed90d`. Both matter when comparing future results. Several scoring corrections landed under the same engine version. Keep the validator build and ruleset revision with any published result so a change in the denominator can be explained later.

## What we measured

The Phase 0 run used a private library of 5,664 distinct chart hashes. The comparisons used the same library as the previous run on Core `9ea2944b`. The expanded sweep was a one-off harness. The [band experiments](../experiments/BandScoring/README.md) preserve the earlier comparisons and stress tests. Their smaller sample sizes and historical failures belong to those revisions.

| Check | Observed result |
| --- | --- |
| 42,896 two-slot lineups | Expert scores, bonuses and miss counts agreed at 30, 60, 120 and 144 FPS. No pair changed from the previous run. |
| 37,232 pairs with distinct parts | Reversing registration at 60 FPS preserved the results. The remaining pairs repeated a part. |
| 42,586 pairs with Hard available | Zero reported misses at 60 FPS. |
| 5,441 guitar, bass and drums trios | Every Expert reference was available and matched the reversed lineup at 60 FPS. |
| Ending flags across difficulties | No mismatches between Big Rock Ending flags and phrase coverage in the scanned five- and six-fret parts, drums or Pro Keys. |

The pair sample includes 12,440 vocal and 2,631 keyboard cases. Each chart used an anchor part paired with selected available parts. These are bot simulations. They cannot establish fairness for human players, every possible roster or every Star Power strategy.

Only one trio changed. On Iron Maiden’s *Aces High (Live)*, a bass fill started ten ticks before the coda. Core discarded the fill but excluded its 54 notes from the denominator while crediting the hits. The previous report had treated an unchanged missing reference as a pass. **Check reference availability independently of score equality.** The corrected run counted 1,392 of 1,392 notes, retained 520,711 bass points and restored a reference of 2,421,781. The bass five-star cutoff increased from 308,671 to 322,393.

## Independent playback check

The [Unity experiment](../experiments/UnityValidation/README.md) produced 17 fresh recordings on two synthetic charts. All passed replay analysis at the four rates above. Native AOT YARL on Apple silicon agreed with Unity on all 17, including the expected eligibility rejection for excessive pauses. A missed finale forfeited 300 bonus points. The mixed-difficulty band scored 1,660 against the same 2,860 reference as its Expert control.

At that revision, the suites passed 300 Unity EditMode tests, 75 YARL tests and 1,424 Core tests with two Core skips. The experiment exercises the game’s save path with injected inputs. Physical devices, microphone capture, audio sync and a full live scene remain outside that evidence.

## Limits of the evidence

- **Official release rehearsal.** The [synthetic rollback test](../experiments/UnityValidation/README.md#phase-1-loopback-rehearsal) cannot establish provenance. A [rehearsal with an official setlist](official-catalog.md#first-official-rehearsal) needs a trusted pre-packaging chart export and matching launcher profile.
- **Large bands.** The [stress experiment](../experiments/BandScoring/README.md#32-player-stress-test) reached 2,273,140,500 points at 30 players. A wider accumulator at the provider cannot recover an already wrapped client total. The pilot now declines scores outside the signed 32-bit range. Wider totals would require changes to gameplay and recording.
- **Public intake.** Keep verification restricted to trusted local files. The [ranked pilot](local-pilot.md#test-ranked-submissions) bounds worker time and monitors memory. Public intake still needs isolation from the service account and enforceable host resource limits. Decide which missing evidence the official provider will accept before crediting a score. See the [policy decisions](ranked-replay-eligibility.md).
