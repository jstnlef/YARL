# Ranked play in the YARL pilot

These rules describe the local prototype and the proposed workflow for a YARG client. They remain open for team review. A provider implementing the [v1 API](provider-api.md) can choose its own competition rules.

## What we can claim

A score can reproduce perfectly and still be unsuitable for a leaderboard. The pilot separates three questions.

1. **Did the score reproduce?** Compare each slot's points and band bonus. Two incorrect allocations can add up to the right total.
2. **Does the replay meet the rules?** A known violation disqualifies the performance. Missing evidence can leave the result unresolved. For example, a band with no playable Expert reference cannot receive a comparable rank.
3. **Who may claim the performance?** A session token proves access to an account at upload. A late pause-menu save can look like a finished song. A player or bot who left early may be missing from the final roster.

The [ranked test mode](local-pilot.md#test-ranked-submissions) assumes live completion and consent. Public credit would require a team decision about which client claims to trust. The pilot uses standard replays. The [deferred recorder design](history/ranked-session-recording.md) could preserve more of an honest client's history, but could still contain false claims.

The [score integrity and moderation proposal](score-integrity.md) covers suspected input reuse, disputed ownership and what to do when a score reproduces but its legitimacy is in question.

## Comparability

The pilot uses the Default preset at normal speed with gameplay modifiers, bots and replay assistance off. It accepts ordinary pauses within YARG's rewind allowance, fixed calibration and either initial No Fail setting. A saved setting cannot prove it remained fixed throughout the song.

Singers can activate Star Power by voice or use manual activation only. Censoring mature content keeps the same board. Verify against the notes available during play and use that same chart for the band's Expert reference. The catalog still identifies the full chart before censorship.

Solo boards separate song, gameplay mode, chart part, difficulty and effective vocal selection. For example, a keyboard player can play a guitar chart. Grouping by part alone would place that performance on a guitar player's board.

The [pilot version policy](versioning.md) applies to new performances only. Replays must retain the versions recorded during play.

## Band comparison

Bands share one board per song. Harder difficulties can earn more points. Two guitarists can play the same part, and adding a player can lower the band's ranking.

YARL divides the band's points, including shared bonuses, by the score of an all-Expert bot performance using the same lineup. The [matched experiment](../experiments/BandScoring/README.md#rerun-with-the-star-power-fixes) found less variation across lineups than the five-star target in all four scenarios. Human players can beat the reference with a different Star Power strategy, so percentages can exceed 100%. Fairness across instruments for human players remains an open question.

| Question | What determines the answer |
| --- | --- |
| Which Expert reference? | Chart and parsing revision, scoring and bot rules, gameplay mode, part and effective vocal selection for every slot. Preserve duplicates. Slot order, human difficulty and account names do not change the reference. |
| Which competitor? | The set of linked accounts and the number of guests. |
| Which performance? | The original slot assignments, difficulties, points, bonuses and reference for that attempt. |

A cooperative vocal performance occupies one scoring slot even with several microphones. A singer choosing HARM2 keeps that selection. Individual singer authorization remains open.

The pilot declines scores outside the game's signed 32-bit range. The [large-band experiment](../experiments/BandScoring/README.md#32-player-stress-test) shows why a wider server accumulator alone cannot recover a total that already overflowed in the game.

## Offline play and ownership

**Proposed client behavior.** People can play offline if they previously linked an account to the selected provider. At song start, capture the destination, consent and accounts seeking credit. Link accounts to people so changing a loadout leaves a person's history intact. Only completing live play creates a queued submission. Save the replay and original scoring chart together when everyone has agreed to share them with that provider. Imported files remain available for analysis. Linking later cannot claim an earlier performance.

**What the server enforces.** Every upload and retry authenticates every linked account. A final decision reserves the exact replay bytes at that provider, including after a rejection. A different key cannot claim the file. This prevents reuse of identical bytes without establishing who played first. See [retry behavior](provider-api.md#decisions-and-retries) for lost responses and renewed sessions.

## Band attribution

In YARL, one [submission](provider-api.md#one-request-for-solo-and-band-play) covers the whole band. Guests contribute to the score. Only linked players receive personal band history, and a band performance earns no solo rank. The [provider contract](provider-api.md#decisions-and-retries) also accommodates providers that evaluate the individual slots separately. At least one account must be linked. No account can occupy two slots.

Alice and Bob with one guest remain the same competitor if they swap parts or bring a different guest. Adding a guest or replacing the guest with a linked player creates a different competitor on the same board. A retry must preserve the original order and guest positions.

The proposed local multiplayer flow keeps all sessions on one device. If anyone needs to sign in again, the game holds the entire submission. This avoids separate approval requests at the cost of sending reusable tokens together. Revisit that tradeoff before supporting participants on separate devices.
