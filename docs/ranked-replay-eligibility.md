# Phase 0 — Official ranked replay eligibility

## Current pilot policy

The official verifier evaluates standard replays using `official-default-v1`. No historical scores are backfilled. [Replay verification](replay-verification.md) describes the catalog and version checks that run before scoring. This policy supersedes the exploratory rules below for Phase 0.

| Check | Decision |
| --- | --- |
| Speed and presets | Require 100% in the header and each frame, the Default preset ID and matching serialized engine parameters. |
| Supported combinations | See the instrument matrix below. Unchecked combinations and embedded custom rock meters remain indeterminate when analysis succeeds. |
| Participants | Allow duplicate parts and mixed difficulties. Reject any recorded replay participant, visible bot or nonzero modifier mask across the whole run. |
| Pauses | Mirror YARG's one-second rewind allowance. A fourth recorded pause within 20 seconds of song time, including exactly 20 seconds, disqualifies the run. Pause duration does not count toward this limit. |
| No Fail and calibration | Accept either recorded No Fail setting and allow fixed calibration. Replay v22 stores signed calibration milliseconds per frame. Use this offset to align engine clocks and the song end. Inputs are already calibrated. The replay cannot establish whether settings changed during gameplay. |
| Completion | Reject empty supported parts and recordings ending before the last note or sustain on any selected supported part. Passing this check cannot establish a normal finish. |
| Scores | Require matching per-player stats, summary scores, bonuses and header sum. A band also needs a valid Expert reference to pass the replay checks. |

`scoreVerified` reports agreement with simulation. `replayEligibility` reports whether the replay passes the rules above. A known violation takes precedence over missing evidence. The overall `eligibility` remains `indeterminate` for a passing replay because ownership and session history are unavailable. No result writes standings. In particular, the game can omit bots and departed players, and a manual save can follow the last note. Practice, failure recovery, seeks and temporary setting changes cannot be ruled out by the file alone. The proposed session recorder is outside the current submission path.

## Current instrument coverage

| Gameplay mode | Ranked chart parts |
| --- | --- |
| Five-fret guitar or five-lane keys | Five-fret guitar, bass, rhythm, co-op and keys |
| Six-fret guitar | Native six-fret guitar, bass, rhythm, co-op and six-lane keys, plus all five-fret parts converted by Core |
| Pro Keys | Pro Keys |
| Four-lane drums | Four-lane drums and Pro Drums |
| Five-lane drums | Five-lane drums |
| Elite drum controls | Four-lane, Pro Drums and five-lane charts |
| Current cooperative vocals | Solo, all harmonies together or an individual harmony part |

Native Elite charts and Pro Guitar/Bass have no supported replay simulation path in the linked Core. They cannot produce verified standings. Six-fret completion follows the recorded orientation. Expert references use standard orientation.

The replay-player rule also applies to recorded vocals. YARL does not separately check the origin version of an embedded vocal session. The pilot assumes Unity's default voice-activated Star Power setting. Completion uses the end of the last selected phrase. One cooperative vocal frame counts as one scoring slot even with multiple microphones. For an Expert reference, Unity assigns the bot one microphone per part through the last populated harmony index. This keeps fixed HARM2 and HARM3 playable independently of the human microphone count. Future reference caches must include the effective vocal selection alongside instrument and mode.

## Historical audit

Audited 2026-12-23 against YARG `e9417444f`, YARG.Core `cc706de3` and YARL `7b27906`. Source paths below are relative to YARG's `Assets/Script` or Core's `YARG.Core` directory. The proposed checks apply to the official service. Local playback and custom provider policy remain independent.

## Decision

**Build a score verifier now. Keep automatic official ranking disabled for replay-only submissions under the proposed strict rules.** A current replay can reproduce a score while leaving the original session, completion and ownership unresolved. The first implementation can report a verified score and an indeterminate eligibility decision together.

Start with one curated chart revision, one participant, `GameMode.FiveFretGuitar` on `Instrument.FiveFretGuitar`, an authored difficulty, 100% speed, the pinned default settings and no modifiers. This is a proposed test scope. Excluding another mode from this pilot says nothing about the legitimacy of that performance.

## Policy baseline from the proposal thread

The [May 12 recap](https://discord.com/channels/1086048856678084609/1495521339472085275/1503832539499069560) revises the original proposal. Treat it as the working direction, with these implementation questions still open.

| Topic | Working direction | What validation needs |
| --- | --- | --- |
| Solo | Separate standings by song, instrument, difficulty and engine preset. | Resolve the effective settings to a provider-approved, versioned preset. Start with Default as a test case. Decide which additional presets qualify and whether exact custom copies count. |
| Band | One board per song, no difficulty split, no bots. Classify the run by the loosest engine timing. | Keep the full roster and individual difficulties for replay, even when they do not partition standings. Define a precedence table for presets. Dynamic windows, strum leniency and other options can make presets incomparable. Store the classification with the result until the display policy is settled. |
| Duplicate parts | The May proposal allowed one contribution per part. The [current band design](ranked-session-recording.md#proposed-official-pilot) allows repeated instruments and parts. | Preserve all participants in simulation and in the Expert reference lineup. Validate account and frame ownership separately. Do not assume a particular normalization by chart count until specified. |
| Band ownership | The [follow-up](https://discord.com/channels/1086048856678084609/1495521339472085275/1503833678424571995) leaves player-to-band association open. | Keep each gameplay slot separate from its account claim. [Official v1](ranked-session-recording.md#official-v1-band-attribution) allows anonymous guests alongside at least one linked participant on the same board as fully linked bands. Never attribute a guest's performance to the uploader. |
| Providers | The [April discussion](https://discord.com/channels/1086048856678084609/1495521339472085275/1495855858410848408) considers per-person logins, ordered display and simultaneous destinations. | Resolve eligibility, consent and retries independently per provider. Display priority must not grant upload permission. |

The [feedback on imported replays](https://discord.com/channels/1086048856678084609/1495521339472085275/1495850629162078299) identifies an ownership gap. The [official v1 decision](ranked-session-recording.md#authenticated-upload-for-official-v1) allows offline play with a prior account link. Only live completion creates a submission, with authentication at upload. Imported files remain available for analysis.

## Evidence from local runs

The three June recordings of the same MIDI chart all name the five-fret guitar **track** but record **ProKeys mode**. This is a supported combination. Unity's FiveLaneKeysPlayer uses the five-fret track with the ProKeys preset. Core replays it with YargFiveLaneKeysEngine. Using instrument alone would put those runs on a guitar board and compare them with the wrong preset.

For each row, a temporary managed .NET 11 probe loaded the matching chart via CacheHandler, read the file with ReplayIO, and called ReplayAnalyzer five times at each of 30, 60, 120 and 144 FPS. Each row yielded one score across 20 calls. The last row reuses the Easy inputs with custom presets for a serialization test.

| Recording | Replay / engine | Header score | Recomputed | Analyzer passes |
| --- | --- | ---: | ---: | ---: |
| June Easy | 15 / 5 | 42,602 | 42,602 | 20/20 |
| June Medium | 15 / 5 | 61,308 | 61,317 | 0/20 |
| June Beginner | 15 / 5 | 44,903 | 45,259 | 0/20 |
| Easy reserialized by current writer | 21 / 9 | 42,602 | 42,602 | 20/20 |

All four had one frame, no recorded frame times, speed 1 in both locations, no modifiers and the default preset ID. Serializing the decoded parameters and comparing them with the current default ProKeys factory output using Unity's five-lane guitar thresholds and speed 1 gave exact matches. Easy included one pause. The two score differences include sustain differences. These observations establish neither their precise cause nor general determinism. The fourth row demonstrates why a current version label alone cannot establish when inputs were recorded. None is a fresh engine 9 guitar performance or an official catalog fixture.

**Recommended solo key** includes chart revision, gameplay mode, chart instrument, difficulty, relevant chart variant, approved engine preset and scoring ruleset revision. Retain these details per band slot for validation even though the band board groups them together. Resolve vocal selection and scoring semantics before admitting vocal runs. Keep account and roster identity separate from board identity.

Sources — Unity `Gameplay/Player/FiveLaneKeysPlayer.cs:81–156`, `FiveFretGuitarPlayer.cs:151–182` in that directory and `BasePlayer.cs:74`. Core `Replays/ReplayFrame.cs:52–79`, `Replays/Analyzer/ReplayAnalyzer.cs:428–539`, `Replays/ReplayIO.cs:235–246`.

## What a file can establish

“Check” means the server can check the supplied data against its own rules. “Partial” means a violation may be observable but absence of evidence cannot clear the rule. All client fields are claims.

| Rule | Evidence and limitations | Official action |
| --- | --- | --- |
| Readable and internally intact | **Check.** ReplayIO verifies header and payload checksums for current files. Valid means decoding succeeded. | Require full data, supported layout, complete consumption and a consistent nonempty roster. Check limits before allocation. Checksums cannot identify the performer. |
| Engine compatibility | **Check declared versions.** Current writer emits replay 21, engine 9, profile 13. The data reader supports replay versions 9–21. Earlier metadata support does not imply simulation support. | Initially allow the tested 21/9 layout only, including supported profile and mode versions. Route older pairs to Incompatible before scoring. Store the client build separately from the validator build and ruleset. |
| Official content | **Check with catalog.** SongChecksum selects a candidate. INI chart bytes and parser options such as HOPO and sustain cutoffs are separate. | Use a trusted chart, format, parse options and release revision. Resolve ambiguous revisions before scoring. Recompute on that chart. This establishes compatibility with official content, not the installation source. |
| Solo and track | **Partial.** Header summaries and frames have independent counts. A frame identifies the chart track, mode and difficulty. Unity writes active non-bots only. | Require one summary and one matching frame, a permitted mode/track pair and an existing nonempty difficulty. Do not extract solo ranks from bands. Require session evidence for solo participation throughout. |
| 100% speed | **Check reported settings.** Header SongSpeed is a float. Each frame has a double SongSpeed and the analyzer uses the latter. No complete speed timeline exists. | Require finite 1.0 in both places for every frame. Record changes during play. A single final value cannot establish constant wall-clock speed. |
| Default engine | **Check effective parameters.** A preset GUID alone is insufficient. Core applies the supplied parameters. | For the initial Default case, check the expected ID and compare every effective field against a versioned server factory. Simulate with fresh server parameters. Reject inconsistent IDs or values under strict default-only policy. |
| Modifiers | **Check recorded mask.** The profile writes CurrentModifiers, including session overrides. Core applies them to notes. | Require exactly zero, including unknown bits. Apply no modifiers to canonical notes. Keep cosmetic settings outside the comparison. |
| Replay participants | **Partial.** ReplayStats.IsReplayPlayer is read from version 14 onward. Earlier versions default false. Unity forwards Player.IsReplay. | Reject any positive flag. Validate summary/frame correspondence. A false flag cannot establish no earlier replay participants or identify an imported recording. |
| Bots and dropouts | **Missing history.** SaveReplay skips bots and inactive players. The binary profile omits IsBot. A dropout can leave one frame. | Never infer human-only or full-session solo play from frame count. Require the initial roster and participation changes. |
| Practice and completion | **Partial.** Normal completion bypasses practice and pure replay playback. The pause menu can save mid-song. The writer has no completion reason. | Reject clear truncation. Require a normal full-song finish and no practice, skips or difficulty changes. A plausible duration alone leaves completion indeterminate. |
| Pauses, failure and No Fail | **Partial.** Pause records carry time and duration. NoFail records a final boolean. Unity separately invalidates scores on excessive rewinds, fail/resume, No Fail changes and auto-calibration. | Decide permitted pause and No Fail behavior explicitly. Preserve invalidation reasons and setting changes. A pause alone is not proof of a rewind violation. Pin the rock meter policy because Core can load a custom preset. |
| Inputs and calibration | **Check stream shape.** Unity records inputs after applying calibration and queuing. Profile calibration is absent from the binary profile. Guitar lacks the session checks used for modern vocals. | Validate finite nondecreasing times, allowed actions, payloads and bounded endpoints before simulation. Preserve ties and legitimate lead-in times. Do not apply calibration twice. Test nonzero calibration at the song boundary. |
| Score, accuracy and FC | **Check by simulation.** Analyzer.Passed compares selected frame statistics. It does not certify header totals, the chart hash, or the session. | Recompute from the trusted chart and settings. Check solo summary and header totals independently. Derive accuracy from hit counts and define FC using instrument-specific miss and overhit behavior. |
| Attribution and human play | **External.** Binary profile saves a name without the profile ID. A checksum can recur on retries or copied files. | Bind authenticated participants to a provider and run. Do not award ownership to the first uploader. Require authorization for each named account claim. Include guests in band scoring without individual credit. A replay cannot prove physical human input. |

## Where the implementation matters

### Capture and completion

Unity `Gameplay/GameManager.cs:705–729,769–816,919–979` saves the replay before the local score gate. `Scores/ScoreContainer.cs:126–145` permits speeds above 1 and optionally bots. Local eligibility is unsuitable for the official board. `Gameplay/HUD/Pause/GenericPause.cs:81–99` uses the same writer mid-song. A successful save sets `_isReplaySaved`, but EndSong resets it before the final save at lines 726–727. One attempt can produce both a mid-song snapshot and a final replay.

Unity `Gameplay/Player/TrackPlayer.cs:137–156,551–573` unregisters dropouts and inhibits saving after difficulty changes. See also `Gameplay/GameManager.cs:498–519,1080–1150` and `Helpers/AutoCalibrator.cs:78–102` for pause and invalidation paths. Store disqualifying events as they occur, even if settings or participation subsequently revert.

Unity `Gameplay/GameManager.Loading.cs:413–441` derives song length from chart end, audio length and the optional end event. Completion waits for an additional delay in song time. The recording stores input time, which can differ from song time by audio calibration (`Playback/SongRunner.cs:456–457`). Store canonical timing bounds per revision. Test lead-in, trailing silence, final sustains and calibration before choosing tolerances. The last input timestamp is not a finish signal.

### Decode and comparison

Core `Replays/ReplayIO.cs:43–105,235–263`, `ReplayInfo.cs:76–159`, `ReplayData.cs:33–73`, `ReplayFrame.cs:45–155` and `ReplayStats/ReplayStats.cs:32–68` define the file evidence. Bound file size, declared lengths, counts, embedded JSON, total inputs and simulated duration. The current decoder allocates from counts before a caller can inspect the result. Add checked reads and resource limits inside the decoding boundary. Isolate decoding and simulation from the API. Reject malformed data separately from transient worker failures.

Core `Game/YargProfile.cs:665–729` lists the actual binary fields. Use this list rather than the profile's saved JSON or runtime properties. Unity `Gameplay/Player/BasePlayer.cs:406–419` records adjusted input times. Core `Engine/BaseEngine.cs:340–369` can move a timestamp forward when queuing. Check ordering before that correction.

For guitar, compare `Engine/BaseEngineParameters.cs:83–106`, `Engine/HitWindowSettings.cs:117–129` and `Engine/Guitar/GuitarEngineParameters.cs:51–64`. Include hit windows and dynamics, lane settings, multiplier and star arrays, sustain and whammy settings, HOPO and strum leniency, infinite front end, anti-ghosting, solo taps and star power overlap. Unity supplies instrument-specific threshold arrays to Core's `Game/Presets/EnginePreset.Instruments.cs:145–162`. Share those constants or pin them with parity tests. Do not accept the replay's own arrays as factory inputs.

For INI songs see Core `Song/Entries/Ini/SongEntry.IniBase.cs:132–164,263–310`. YARL's `Leaderboards/Endpoints/GetSongStatusEndpoint.cs` currently treats catalog membership as submission permission. Distinguish song support from run eligibility.

### Simulation and results

Core `Replays/Analyzer/ReplayAnalyzer.cs:156–207,252–321,546–581` queues inputs up to the supplied replay length, falling back to the last input for nonpositive lengths. Its default schedule adds random jitter. FrameTimes are optional in Unity (`Gameplay/GameManager.cs:366–369`). The public simulation loop generates times even when frame data is present. The internal explicit-time overload changes end-clamping behavior. Define one deterministic schedule with an explicit canonical end, verify that all eligible inputs are consumed and test the endpoint behavior separately. Keep jittered simulations for diagnostics.

Core `Engine/BaseStats.cs:35,122,208,366–400` includes coda bonuses in TotalScore but omits them from serialized frame stats. `ReplayAnalyzer.cs:639–671` compares individual components without a direct total or band-bonus check. Compare the simulated score with the solo summary independently. Do not require a deserialized frame total to contain coda points it never stored. Unity clears FC on overhits as well as misses (`Gameplay/Player/TrackPlayer.cs:1349–1383`). Test a trailing overstrum even with every note hit.

Unity `Gameplay/GameManager.cs:357–371,820–856,935–972` adds BandBonusScore in gameplay and local results but writes a replay header sum of individual scores. Define and test one server band aggregate before admitting bands. Include shared star power, duplicate slots, unison bonuses and roster changes.

## Proposed decision order

1. Bound and decode the file. Reject malformed or contradictory evidence. Return Incompatible for unsupported formats, engine pairs or an unimplemented mode.
2. Resolve the official chart revision and ruleset. Reject unknown content or explicit policy violations. Keep infrastructure failures retryable.
3. Check parameters and inputs, then reproduce the score. Report an explicit mismatch for a supported pair. Preserve diagnostics without implying cheating.
4. Check session and account evidence independently. Missing required evidence yields Indeterminate. Only Accepted can update standings. Never substitute a successful simulation for missing session evidence.

## Minimum next work

See the [ranked session recording proposal](ranked-session-recording.md) for the capture lifecycle, evidence and submission boundaries.

- **Core** — Add a pure verifier for the pilot with explicit chart, ruleset and time bounds. Return simulated stats, per-rule results and reason codes. Keep ordinary replay playback unchanged.
- **Unity** — Capture start mode, original roster and participant kinds, joins/dropouts, replay assistance, practice/seek, speed or difficulty changes, local invalidation reasons, start/end clocks and finish reason. Capture client build separately. Choose a versioned replay extension or submission record linked to the exact replay. Missing fields on older files stay unknown. These claims improve honest-client classification but remain client assertions.
- **YARL** — Own trusted chart revisions, parser settings, compatibility policy, validator build and authenticated run-to-account bindings. Keep personal replays and input data private by default. Reserve official credit for live completions and their queued retries.
- **Fixtures** — Record fresh current-engine guitar plays on one official chart with misses, sustains, star power, calibration, pauses and a coda. Pair them with a keys-on-guitar run, an early save, a dropout, a bot, a replay participant, practice, speed changes, custom hit windows, modifiers and failed/resumed play. Exercise inconsistent summaries, invalid counts, out-of-order inputs and unsupported versions with synthetic tests. Require managed/native agreement and identical repeated deterministic results before enabling ranking.
