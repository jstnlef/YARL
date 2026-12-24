# Historical replay evidence audit

This preserves the policy discussion and measurements from the original investigation. The [official pilot decisions](ranked-replay-eligibility.md) supersede its proposed scope and recorder work.

Audited 2026-12-23 against YARG `e9417444f`, YARG.Core `cc706de3` and YARL `7b27906`. The original implementation survey is preserved in `docs/ranked-replay-eligibility.md` at YARL `b3a7dc8`. The proposed checks apply to the official service. Local playback and custom provider policy remain independent.

## Original decision

**Build a score verifier now. Keep automatic official ranking disabled for replay-only submissions under the proposed strict rules.** A current replay can reproduce a score while leaving the original session, completion and ownership unresolved. The first implementation can report a verified score and an indeterminate eligibility decision together.

The original proving case was one five-fret guitarist on an authored part at normal speed with default settings. The [final experiment](phase-0.md) covered a broader sample.

## Policy baseline from the proposal thread

The [May 12 recap](https://discord.com/channels/1086048856678084609/1495521339472085275/1503832539499069560) revises the original proposal. Treat it as the working direction, with these implementation questions still open.

| Topic | Working direction | What validation needs |
| --- | --- | --- |
| Solo | Separate standings by song, instrument, difficulty and engine preset. | Resolve the effective settings to a provider-approved, versioned preset. Start with Default as a test case. Decide which additional presets qualify and whether exact custom copies count. |
| Band | One board per song, no difficulty split, no bots. Classify the run by the loosest engine timing. | Keep the full roster and individual difficulties for replay, even when they do not partition standings. Define a precedence table for presets. Dynamic windows, strum leniency and other options can make presets incomparable. Store the classification with the result until the display policy is settled. |
| Duplicate parts | The May proposal allowed one contribution per part. The [current band design](ranked-replay-eligibility.md#band-comparison) allows repeated instruments and parts. | Preserve all participants in simulation and in the Expert reference lineup. Validate account and frame ownership separately. Do not assume a particular normalization by chart count until specified. |
| Band ownership | The [follow-up](https://discord.com/channels/1086048856678084609/1495521339472085275/1503833678424571995) leaves player-to-band association open. | Keep each gameplay slot separate from its account claim. [Official v1](ranked-replay-eligibility.md#band-attribution) allows anonymous guests alongside at least one linked participant on the same board as fully linked bands. Never attribute a guest's performance to the uploader. |
| Providers | The [April discussion](https://discord.com/channels/1086048856678084609/1495521339472085275/1495855858410848408) considers per-person logins, ordered display and simultaneous destinations. | Resolve eligibility, consent and retries independently per provider. Display priority must not grant upload permission. |

The [feedback on imported replays](https://discord.com/channels/1086048856678084609/1495521339472085275/1495850629162078299) identifies an ownership gap. The [official v1 decision](ranked-replay-eligibility.md#offline-play-and-ownership) allows offline play with a prior account link. Only live completion creates a submission, with authentication at upload. Imported files remain available for analysis.

## Evidence from local runs

The three June recordings of the same MIDI chart all name the five-fret guitar **track** but record **ProKeys mode**. This is a supported combination. Unity's FiveLaneKeysPlayer uses the five-fret track with the ProKeys preset. Core replays it with YargFiveLaneKeysEngine. Using instrument alone would put those runs on a guitar board and compare them with the wrong preset.

For each row, a temporary managed .NET 11 probe loaded the matching chart via CacheHandler, read the file with ReplayIO, and called ReplayAnalyzer five times at each of 30, 60, 120 and 144 FPS. Each row yielded one score across 20 calls. The last row reuses the Easy inputs with custom presets for a serialization test.

| Recording | Replay / engine | Header score | Recomputed | Analyzer passes |
| --- | --- | ---: | ---: | ---: |
| June Easy | 15 / 5 | 42,602 | 42,602 | 20/20 |
| June Medium | 15 / 5 | 61,308 | 61,317 | 0/20 |
| June Beginner | 15 / 5 | 44,903 | 45,259 | 0/20 |
| Easy reserialized during the audit | 21 / 9 | 42,602 | 42,602 | 20/20 |

All four had one frame, no recorded frame times, speed 1 in both locations, no modifiers and the default preset ID. Serializing the decoded parameters and comparing them with the then-current default ProKeys factory output using Unity's five-lane guitar thresholds and speed 1 gave exact matches. Easy included one pause. The two score differences include sustain differences. These observations establish neither their precise cause nor general determinism. The fourth row demonstrates why a current version label alone cannot establish when inputs were recorded. None is a fresh engine 9 guitar performance or an official catalog fixture.
