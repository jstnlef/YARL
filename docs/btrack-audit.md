# Can two releases share a leaderboard?

**BTrack alone cannot establish scoring equivalence.** Keep the exact catalog revision used to verify an attempt. Decide separately whether two releases can share standings. An unrelated edit to a release manifest should leave existing boards alone.

## Results after the Core fixes

YARG.Core `442015c7` covers Beginner wildcards, simultaneous five-lane drum hits, Big Rock Endings and native Pro Keys. All 178,060 sampled parts returned hashes. Across 702 groups with repeated BTracks, 3,048 bot performances agreed on scores and bonuses within each gameplay mode. The original two-song drum fill discrepancy disappeared on all 36 affected parts.

The scan-chart alignment alone changed 173,501 hashes relative to Core `7deb832d`. Of these, 173,067 differed only in tempo data and 434 also changed guitar or bass tap flags. All 4,422 bot comparisons, including the repeated groups, preserved scores, bonuses, hits and misses. Human inputs at a tap boundary can still play differently. Compare releases under the same validator build and review ruleset changes separately.

## Original audit

The following examples document behavior **before the fixes** in the results above. They describe YARG.Core `8b148a2a` and YARL `65fc3bc2` with the pending catalog revision work. The release comparison ran in a disposable copy. The library was a private development sample, unrelated to official release provenance.

## The same replay and both identifiers can give different scores

In the catalog rollback test, put three green notes on Easy guitar at ticks 384, 768 and 1152 with 192 ticks per quarter note. Give only the first a 48-tick sustain. Record the three strums on Beginner. Import the same chart again with only `sustain_cutoff_threshold = 96` added to `song.ini`.

The original replay verified at **157**. The second import scored **150** and correctly failed score verification. The replay song checksum and Beginner BTrack were identical across imports. The Easy BTrack changed as expected. The INI and manifest digests distinguished the imports. Only the server's chosen revision is known here. The replay cannot tell us which INI was installed when the person played.

Beginner turns these notes into wildcards. The original guitar and drum BTrack mappings skipped wildcards and still reported success. That could discard the entire playable note sequence. Treat a successful hash lookup as insufficient evidence of coverage.

## Other controlled comparisons

| Change | BTrack | Observed result |
| --- | --- | --- |
| Remove the global `[coda]` marker from the [Unity Keys fixture](../experiments/UnityValidation/README.md) | Same | The same Expert inputs scored 500 then 300. The missed finale replay scored 100 then 200. |
| Add green to an orange hit on Expert five-lane drums | Same | Three hits became four. The bot scored 150 then 200. Adding red instead produced a different hash. |
| Append a tempo change at tick 3000 after the last note at tick 1152 in the Unity solo fixture | Different | The same replay still matched all checked stats at 200 points. |
| Change only the embedded title in that fixture | Same | The song checksum changed. Replay stats still matched at 200. |
| Extend the last guitar note by 96 ticks | Different | The same inputs scored 200 then 226. |

The modified Unity charts were passed directly to Core's replay analyzer to isolate gameplay. Their changed song checksums would ordinarily route them to separate catalog entries. Equal results for one input stream cannot prove equivalence for every performance.

The coda marker determines whether the Keys fill counts as a Big Rock Ending. The earlier BTrack encoding recorded coda state for drum freestyles but omitted this Keys distinction. For five-lane drums, orange and green mapped to the same lane. At the same tick the cymbal flag won and the second hit disappeared. The library contained 240 distinct charts with a guitar, bass or Keys ending and 187 with simultaneous orange and green pads. These counts measure exposure, not incorrect scores.

## Library check

Loaded all 5,668 entries in the scan snapshot, spanning 5,664 distinct song checksums. Counted nonempty source difficulties, including generated and converted tracks, before expanding gameplay modes. These counts describe loaded parts, not menu availability.

- Of 165,608 non-vocal parts, 5,252 native Pro Keys parts had no BTrack. All 28,720 Beginner parts returned one despite the wildcard omission. The other 131,636 returned hashes. The sample had no six-fret rhythm, six-fret co-op or six-lane Keys parts.
- All 12,452 resolvable vocal selections returned a hash when mapped to their source at Expert. In the Unity recordings, direct requests for `PartyVocals` failed. Medium Harmonies also failed at Medium on the source. HARM2 and full Harmonies shared the same composite Expert Harmony hash. Preserve effective selection and played difficulty separately.

Grouped by source instrument, difficulty, effective vocal selection and BTrack. Required at least two distinct song checksums per group. Compared the same gameplay mode within each group using default parameters, normal speed, right-handed bots and 60 Hz updates. Rechecked the hashes on load. All 6,872 solo simulations across 595 entries finished without misses.

| Repeated source groups | Groups tested | Groups with different scores in at least one mode |
| --- | ---: | ---: |
| Beginner | 412 | 290 |
| Easy through Expert Plus, including Expert vocal sources | 555 | 0 |

The other difficulties had limited overlap in the library. The controlled Keys and drum examples above demonstrate why a clean sample there cannot establish general equivalence.

## Bands also depend on Expert

Found 57 Easy, Medium or Hard drum groups with matching played BTracks and different Expert BTracks across seven chart pairs. For each, ran two copies of that same part together and calculated the [all-Expert reference](ranked-replay-eligibility.md) with YARL. All 57 comparisons had identical played totals and different references, with no misses.

For example, two Hard Pro Drums players earned 2,386,440 points on both charts. References of 2,790,600 and 2,706,600 produced **85.52% and 88.17%**. Even a perfect fingerprint of the played part alone would miss this change.

## Release policy

Keep `ReplayInfo.SongChecksum` for chart lookup and retain the manifest, submitted scoring digest, validator build and ruleset used for verification. Keep the original chart and INI in the release archive. Use BTrack to help review changed releases. Require an explicit compatibility decision before carrying scores across revisions with uncertain coverage. A different BTrack can also merit review before resetting scores.

Distinguish unsupported parts explicitly because `GetLeaderboardHash` silently falls back to the song checksum. Include mode, source, difficulty and effective vocal selection in the comparison. For bands also compare the full Expert reference lineup, preserving duplicate slots, and verify shared bonuses.
