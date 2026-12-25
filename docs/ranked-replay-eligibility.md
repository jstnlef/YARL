# Official pilot decisions

These are product decisions for the official provider. Custom providers can choose different rules. The [loopback pilot](../README.md#ranked-submission-pilot) assumes trusted test performances with consent and live completion. Before public credit, decide whether to trust the game to submit only finished runs with permission from everyone seeking credit. The [original evidence audit](eligibility-audit.md) preserves the Discord discussion and June experiments.

## What we can claim

Keep three questions separate.

1. **Did the score reproduce?** A valid file can still carry a wrong score. Even a matching band total can hide points or shared bonuses assigned to the wrong players.
2. **Does the supplied evidence satisfy the competition rules?** A disqualifying fact settles the question. Unchecked settings and missing evidence stay unresolved. A successful simulation of a modified performance is still useful for local analysis.
3. **May the provider publish this performance for these people?** A pause-menu save just after the final sustain can resemble a completed song. A bot or departed player may be absent from the final roster. Session checks establish access to the linked accounts. They cannot establish who played or prove consent at song start.

Use YARG's standard replay format for the pilot so players can keep their existing workflow. A [session recorder](ranked-session-recording.md) could explain more of an honest client's history, but a client can still make false claims. Before publishing, explicitly decide which claims the official service will accept from the game and which require stronger evidence. Keep analysis available independently.

## Comparability

Start with the Default preset at normal speed, without gameplay modifiers, bots or replay assistance. Preserve ordinary pauses within YARG's rewind allowance, fixed calibration and either initial No Fail setting. These choices keep ordinary local play accessible. A saved setting cannot prove it stayed fixed throughout the song. Local score validity and official competition policy have different goals.

Launch without historical backfill. In the [June sample](eligibility-audit.md#evidence-from-local-runs), repeated analysis was stable even when it disagreed with the original score. Reserializing old inputs also produced a newer format label. Use fresh recordings for acceptance tests. Keep chart identity independent of file versions, and treat a scoring change that breaks comparability as a ruleset decision.

For solo standings, distinguish gameplay mode from chart part. A five-lane keyboard player can play a guitar chart. Grouping by part alone would compare two different ways of earning points. Preserve difficulty, effective vocal selection where applicable and the approved ruleset. Additional preset divisions remain open.

## Band comparison

Use one band board per song under a given ruleset. Preserve repeated parts. Playing with two guitarists is an intended use of YARG. Harder difficulties should have a natural scoring advantage, and adding another person can lower the result.

Compare the band's points with an all-Expert bot playing the same lineup. The [matched experiment](../experiments/BandScoring/README.md#rerun-with-the-star-power-fixes) found less variation across lineups than the five-star target in all four tested scenarios. A lineup-specific reference lets guests, repeated parts and mixed difficulties share a board. Alternative Star Power paths can beat the bot, so leave the percentage uncapped. The experiment leaves fairness across instruments for human players open.

For the pilot, keep a performance local if its reconstructed points exceed the signed 32-bit range of the game and replay header. The [large-band experiment](../experiments/BandScoring/README.md#32-player-stress-test) shows why the client and file format need a wider score before accepting those totals.

Keep these identities distinct.

| Question | What matters |
| --- | --- |
| Which board? | Song and comparable ruleset. |
| Which reference? | Exact chart and parsing revision, scoring and bot policy, and all scoring slots including duplicates. Keep gameplay mode, part and effective vocal selection. Order, human difficulty and account names should make no difference. |
| Which competitor? | Linked people and guest count. |
| Which performance? | The actual slot assignments, difficulties, points, shared bonuses and original reference for this attempt. |

A cooperative vocal performance occupies one scoring slot even with several microphones. A singer choosing HARM2 must retain that selection. Decide how individual singers authorize credit before promising per-singer history.

## Offline play and ownership

For official v1, allow offline play with a prior link to the destination provider. At start, freeze the intended destination, consent and account for each person seeking credit. Only live completion creates a submission. Imported files can be analyzed. Linking later cannot claim an earlier performance.

Authenticate at upload. A delayed upload or retry keeps the original account claims, destination, request identity and exact replay bytes. Renew expired credentials for the same accounts and respect revoked consent. A provider switch must never redirect queued work. An identical retry should return the previous decision. Reject changed bytes or claims under the same request identity.

One replay file can receive one final decision at this provider. Reserve the exact bytes after either credit or rejection, across all rulesets. Reject a different request key even if the accounts or competition rules have changed. This prevents a second claim using the same file. It cannot prove the first claimant played.

Use the future person identity for links. A loadout change must not move a person's history. The planned profile split matters for final client attribution and can proceed independently of verifier work.

## Band attribution

Linked bands and guest bands compete together. Require at least one linked participant at start. All-guest attempts stay local.

For local multiplayer, the game manages every linked session on one machine. Use [one submission](provider-api.md#one-request-for-solo-and-band-play) for solo and band play. Authenticate every linked account with its current session at upload. Hold the whole submission if someone needs to sign in again. This keeps everyone on equal footing and avoids a separate request per person. The tradeoff is that the submission handler receives reusable session tokens. Revisit this choice before supporting participants on separate devices.

Count every contribution. Only linked participants receive personal band history. A band performance earns no solo rank. Repeated parts permit distinct players on the same instrument, never multiple claims for one account.

Alice and Bob with one guest remain the same competitor if they swap instruments or bring a different guest. Adding a guest or replacing a guest with a linked person creates a different competitor on the same board. Preserve the original roster on retries, including which slots belonged to guests.
