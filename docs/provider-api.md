# YARG provider API v1

The [OpenAPI schema](provider-v1.yaml) defines the proposed contract for YARG, a website and other providers. YARL implements it for [local testing](local-pilot.md). The private [analysis mode](local-pilot.md#analyze-a-replay) shares the submission path and cannot award credit.

**The server decides eligibility, rank and ordering. The game presents the results.** A provider can award solo credit from a multiplayer replay, rank bands by points or offer several engine presets. YARL's [pilot rules](ranked-replay-eligibility.md) describe one implementation.

For a read-only client, start with [discovery](#connect-to-a-provider), [standings](#browse-standings) and [error handling](#handle-failures). Public boards require no credentials. Keep local scores and replays available when a provider is unreachable or incompatible.

The [contract test](../YARL.Tests/Api/OpenApiTests.cs) runs with the YARL test suite. It checks HTTP messages against the schema for every public operation. When adding an operation, exercise it there too. Keep behavioral tests for rules the schema cannot express, such as preserving the same roster across retries.

## Connect to a provider

Treat the configured base URL, including any path prefix, as one destination. Append the paths below relative to that base. Use HTTPS outside loopback development. Keep credentials and queued attempts scoped to that destination. Never forward credentials or replays across origins on redirect. Treat provider names, types and song metadata as display information. Identify a trusted destination by its configured URL, independently of what it calls itself.

1. Fetch `GET /provider/info` without credentials. Require a successful v1 envelope with the declared capabilities and the advertised replay and engine versions. Ignore additional response fields. Missing required fields or another API major make the provider incompatible. A timeout leaves its status unknown.
2. Fetch `GET /songs/{songHash}/status` with the 40-digit hexadecimal replay song checksum. Accept either case. An unknown song returns a successful status response. A malformed hash fails with `invalid_song_hash`.
3. Enable each action only when its gates pass. Refresh discovery and song status before a first upload. If a provider changes while an attempt is queued, keep the attempt with its original destination.

| Action | Required capabilities and checks |
| --- | --- |
| Inspect eligibility | Both mandatory endpoints work. No sign-in required. |
| Browse solo standings | `supportsLeaderboardRead` and an available board. |
| Browse bands | Also require `supportsBand`. |
| Sign in or update a profile | `supportsAccounts`. Registration additionally needs `supportsAccountRegistration`. |
| See my standings | Both read and account capabilities plus a valid session. |
| Submit | Account and replay upload capabilities, eligible song, `submissionAllowed`, permission to share the [scoring chart](#scoring-chart) and a valid session for each linked participant. Bands also require band support. |

Use the advertised versions for guidance. The server decides whether a new attempt qualifies under its [current policy](versioning.md), including when the client recorded it offline. In YARL, song eligibility describes the active catalog. Upload availability can change independently of that catalog.

| Song status | What the client can show |
| --- | --- |
| `songEligible: false` | The provider has no board for this hash. YARL returns `not_in_official_catalog` even when uploads are paused. |
| `songEligible: true`, `submissionAllowed: false` | The song meets the content policy. Show existing standings when reads are enabled. YARL reports `replay_upload_disabled` for submissions. |
| `submissionAllowed: true` | The provider checks the attempt, versions and accounts at submission time. |

## Browse standings

These examples use the guitar fixture from the [local guide](local-pilot.md#browse-without-an-account). The last request requires a bearer token.

```http
GET /leaderboards/song/8fb221dbbe1f3206663e695520ed1b988e0e2a89/solo?gameMode=FiveFretGuitar&instrument=FiveFretGuitar&difficulty=Expert&enginePreset=Default
GET /leaderboards/song/8fb221dbbe1f3206663e695520ed1b988e0e2a89/band
GET /leaderboards/me/summary?songHash=8fb221dbbe1f3206663e695520ed1b988e0e2a89
```

Use case-sensitive YARG names for the gameplay mode, chart part and difficulty. For vocal modes include the effective `vocalSelection` even when there is a single microphone. A cooperative vocal part occupies one scoring slot. An unsupported combination returns `invalid_board`. An unknown song returns `board_not_found`. A supported board without scores returns an empty page.

### Solo engine presets

Discovery may include `enginePresets`, an ordered list of case-sensitive solo board names. For example, a provider advertising `["Default", "Casual", "Precision"]` accepts `&enginePreset=Precision` on the solo query. Omit the filter for the first board. Hide the selector when the list is absent or has only one entry. An absent list means the provider offers no preset filter.

Providers offering the filter include `enginePreset` on every solo standing, including those in personal summaries and submission results. The summary spans all presets. Band boards can combine different presets. YARL advertises only `Default` and returns `invalid_board` for unknown, empty or repeated presets or a preset filter on a band or summary query. The provider determines eligibility from the replay independently of the board being viewed.

### Presenting ranks

Keep the provider's order and `rank`, including ties and gaps. Preserve guest positions (`account: null`) and repeated parts. Show `score` in points for solo standings and bands without an Expert reference. When the provider supplies a positive `expertReferenceScore` for a band, display `100 × score / expertReferenceScore` without a cap. Never sort by the displayed value.

YARL shows one best per [competitor](../GLOSSARY.md#crediting-a-score) and always supplies the reference for [bands](ranked-replay-eligibility.md#band-comparison). Equal scores share rank (1, 1, 3). The earlier entry wins a personal tie and appears first in a display tie.

### Replay downloads

A standing may include a public `replayUrl` such as `file/replay/solo-1.replay`. It belongs to that entry, which may be an earlier personal best. Offer a download only when the player requests it and the path is valid. Resolve it under the configured provider base URL, preserving any prefix. The [example request](../experiments/ProviderClient/ReplayRequest.cs) accepts only relative paths with simple segments. Use a separate client without credentials, cookies or redirects.

A successful GET returns the original replay bytes as `application/octet-stream`. Enforce the replay size limit while reading and validate the recording before opening it. A missing or invalid link, failed download or unsupported replay leaves the standing visible. Download availability is live. An earlier receipt or board page may describe a score whose recording has since been removed.

**Publishing is optional and off by default.** A provider can advertise `supportsReplayPublishing: true`. Check this capability before including `publishReplay: true` in each linked participant’s claim on the first upload. Ask separately from submitting a score. Public files include the original player names, settings and inputs. Every player must opt in for that provider before play. Missing consent or a guest keeps the entire replay private, even if the provider awards individual credit. Never add permission to a queued attempt.

YARL advertises publishing when both reads and ranked uploads are enabled. It stores the original bytes of consenting personal bests in SQLite. A tie preserves the first best. A better score replaces its download even if the new performance is private. Retirement removes the recording. Inactive songs and disabled band boards cannot serve downloads. A retry returns the original decision and cannot restore a removed file. Turning sharing off cancels queued public submissions and leaves private attempts intact. It cannot withdraw a published recording or recall copies that players have downloaded.

### Pagination

Request 1–100 entries with `limit` (default 25). Pass the opaque `nextCursor` as `cursor` with the original filters until it is null. Keep each sequence with its provider. YARL holds the submission snapshot fixed while display names can change.

Each YARL cursor lasts 15 minutes and is bound to the filters and, for personal reads, the signed-in account. Changing filters or restarting the server invalidates it. On `invalid_cursor` or `cursor_expired`, discard the partial sequence and start again.

The personal summary lists the caller's best solo results and linked band standings, newest best first. Omit `songHash` for all active songs. One account can appear in multiple bands on the same board.

## Authenticate and submit

Send a UTF-8 JSON object with `username` and `password` to `POST /user/login` or, when offered, `POST /user/register`. Both return `token`, `expiresAt` and `account`. Use the provider and `account.accountId` together to identify a person across sessions. Display names can change and need not be unique.

Send `Authorization: Bearer <token>` for personal standings and these account actions.

- `POST /user/profile` returns the current account.
- `PATCH /user/update` accepts a JSON object with `displayName` and returns the updated account. The login name stays the same.
- `POST /user/logout` revokes only the supplied token and returns HTTP 204 with no body. Discard the token locally. A missing, invalid, expired or revoked token returns HTTP 401 with `session_expired`.

### YARL pilot defaults

Usernames accept 3–32 ASCII letters, digits, underscores or hyphens and compare without regard to case. Passwords accept 15–128 Unicode code points and preserve whitespace. Display names start as the username. Updates trim surrounding whitespace and accept 1–32 code points without control characters. Keep account requests within 4 KiB.

Sessions expire 30 days after issue. Signing in again leaves other sessions intact. Registration and login share a limit of 10 requests per minute per client IP. These are pilot choices for YARL. Other providers can set their own limits.

### One request for solo and band play

Under the [proposed offline workflow](ranked-replay-eligibility.md#offline-play-and-ownership), the game keeps the original destination, ordered claims, replay and scoring chart together with one submission UUID.

At upload, resolve the current session for each linked account at that destination. Send one multipart `POST /submissions` with the UUID in `Idempotency-Key`. Include `replayFile` and `scoringChart` as two `application/octet-stream` parts and one `application/json` part named `participants`. Send participants first when practical so an invalid session can stop an upload early. The pilot accepts any part order, a replay up to 32 MiB, a scoring chart up to 16 MiB and up to 1 KiB for the optional `gameVersion`. The provider authenticates everyone through `participants`. Omit the `Authorization` header.

Solo play sends a one-element array. For Alice, a guest and Bob in replay slot order, send the following array.

```json
[
  { "accountId": "alice-id", "token": "<alice-session>" },
  null,
  { "accountId": "bob-id", "token": "<bob-session>" }
]
```

YARL checks up to 32 slots in one request. Keep the UTF-8 participants part within 16 KiB. Each linked slot requires `accountId` and `token`. The optional [publishing permission](#replay-downloads) defaults to false. A missing field or duplicate JSON property returns `invalid_form`. All-guest rosters, duplicate accounts, a token belonging to a different account or a band on a solo-only provider return `invalid_claims`.

The provider checks each token against its account and requires exactly one entry per replay slot. Guests may repeat. The client is responsible for consent. The pilot cannot verify consent from the replay or tokens. YARL awards only band credit for a multiplayer performance. Other providers can return several [results](#decisions-and-retries).

These tokens can be reused for other account actions. Keep them in the game's provider-specific session store. Exclude them from queued attempts, replay files, submission records, traces, logs and error responses. Disable request body logging for this route. Never forward a submission on redirect.

### Optional song metadata

The replay already supplies title, artist and charter. A client may add one `songMetadata` part with content type `application/json` for providers that display more information. Send at most 8 KiB of UTF-8 JSON. All five fields are optional strings. Omit missing values or use `null`. Duplicate keys and extra fields return `invalid_form` in YARL.

```json
{
  "album": "Example Album",
  "year": "2008",
  "genre": "Rock",
  "source": "example",
  "playlist": "Set One"
}
```

Include only an authored playlist label. YARG can derive `SongEntry.Playlist` from local folders, so omit it if its origin is uncertain. The [reference client](../experiments/ProviderClient/SubmissionRequest.cs) skips oversized metadata and still sends the performance.

Treat these fields as untrusted display text. They cannot establish official status, change scoring, or identify a submission. YARL validates the shape and discards the labels. Its release manifest supplies the official song information.

### Scoring chart

Every v1 submission includes the same complete scoring data for a given song, regardless of the lineup. Call `ScoringChartIO.Serialize(chart)` on the original loaded chart before applying player modifiers. The result includes timing, notes and phrases for every supported instrument and difficulty. This lets a provider reproduce unisons and the all-Expert band reference without receiving a song archive. Never attach a source file, path, audio, artwork or lyric text.

Obtain permission to share the scoring data with the selected provider. For offline attempts, save the exact chart bytes alongside the replay. Keep the attempt local if either file is missing. The [example request builder](../experiments/ProviderClient/SubmissionRequest.cs) sends both in one request. Preserve the destination URL prefix and disable redirects.

A provider that accepts unseen songs can return `songEligible: true` and `submissionAllowed: true` for an unknown hash. It must decide how to establish scoring identity and handle conflicts. The replay checksum identifies the source chart file and cannot be reconstructed from the scoring data. Never let an upload silently replace a trusted chart. A provider can compute [BTrack hashes](btrack-audit.md#bands-also-depend-on-expert) from the decoded scoring chart to compare individual parts. A matching played part alone cannot verify the source file or the Expert reference for a band.

YARL looks up that checksum in the [release manifest](official-catalog.md). The worker compares the SHA-256 digest of the uploaded chart with the trusted digest before calling `ScoringChartIO.Deserialize`. A mismatch returns `scoring_chart_mismatch` without consuming the submission key. A match lets the worker simulate the replay and check the score, eligibility and any Expert reference. Uploaded files are temporary.

### Decisions and retries

If Bob's session expires, the provider returns HTTP 401 with `code: session_expired`. The `errors` object identifies each affected slot by its zero-based position, for example `{"participants[2].token": ["session_expired"]}`. Hold the entire attempt until Bob signs in again. Retry with his new token in the same position. Never drop a linked participant, replace one with a guest or switch accounts. Stop on revoked consent.

YARL authenticates every linked account on each retry. Reuse the original submission key. Changing the replay bytes, scoring chart bytes, unanimous publishing permission or ordered account IDs (including guest positions) under that key returns `idempotency_conflict`. Renewed tokens, multipart boundaries, song metadata and optional game version diagnostics can change. YARL stores the original `gameVersion` for diagnostics and never uses it to decide eligibility.

If uploads pause, retain pending attempts until the provider accepts uploads again. Once a request may have reached the provider, preserve the exact publishing choice sent, even if publishing support changes. After confirming continued consent and upload support, retry with the same key to recover a lost receipt. A new song eligibility check could hide an existing decision after a catalog change.

An identical retry returns its original decision. A provider can report `submission_in_progress` for a concurrent retry. Once YARL credits or rejects a recording, submitting identical bytes under another key returns HTTP 409 `replay_already_submitted` across all accounts.

A final HTTP 200 receipt contains `submissionId`, `songHash` and a nonempty `results` array. Process every result. Each target appears at most once. The array order has no attribution meaning.

| Result field | Meaning |
| --- | --- |
| `slot: null` | The whole band. A credited standing contains the band roster. |
| `slot: 0`, `slot: 1`, … | Individual result for that zero-based replay slot, even when two players chose identical parts. A solo upload uses slot 0. |
| `outcome: credited` | Includes `personalBest` and the competitor's `standing` on this song at decision time. A false personal best flag means the standing describes an earlier entry. |
| `outcome: rejected` | Includes one or more `reasons`. This target earned no standing from this attempt. |

For example, a provider can reject the band and still credit slot 1 on its Precision solo board. The [schema](provider-v1.yaml) includes this example under `Decision`. Read the credited account from the standing. Only authenticated accounts on this submission can receive credit. The slot identifies the submitted performance even if the provider credits several results to one uploader. Never infer ownership from a replay profile name.

An omitted target received no separate decision. YARL returns a single result for slot 0 or the whole band. Treat the entire receipt as final, including mixed outcomes. Never resubmit individual slots. On retry, targets, outcomes, bests, points, ranks and account IDs stay fixed. Display names and download availability can change. Read the board again for current rank.

A failed attempt to verify a new submission creates no decision. A roster length that disagrees with the decoded replay returns `invalid_claims` before simulation. An unresolved assessment, such as a missing Expert chart for a band, returns `eligibility_unresolved`. An internal failure computing that reference returns `reference_failed`. A completed assessment that fails competition rules returns `rejected` with stable reasons such as `score_or_stats_mismatch`. Current standings include only active credits.

YARL returns `verification_limit` when the deadline or working set watchdog stops a worker, or when the worker reports managed heap exhaustion. An abrupt exit without a known cause returns `verification_failed`. Both leave the attempt undecided. If the upload limit is full, YARL returns `rate_limited` before reading the body. If both workers are occupied, it returns `provider_unavailable` for requests that need simulation. An authenticated retry of an existing decision needs no worker.

## Handle failures

A successful JSON response uses `{"success": true, "data": ...}`. Application errors use HTTP failure status and `application/problem+json`. Branch on `code` and `retryable`. Optional field errors and titles are diagnostic. The private verifier uses the same error convention.

| Status | Example codes | Client action |
| --- | --- | --- |
| 400 | `invalid_json`, `invalid_username`, `invalid_password`, `invalid_display_name`, `invalid_song_hash`, `invalid_board`, `invalid_cursor`, `invalid_form`, `scoring_chart_mismatch`, `invalid_replay`, `unsupported_replay_version`, `unsupported_engine_version`, `not_in_official_catalog`, `invalid_speed`, `invalid_inputs`, `invalid_pause` | Correct the request or keep the attempt local. |
| 401 | `invalid_credentials`, `session_expired` | Authenticate the original accounts again. |
| 403 | `https_required`, `consent_revoked`, `invalid_claims`, `local_analysis_only`, `local_pilot_only`, `replay_upload_disabled` | Stop. Refresh availability before offering submission again. |
| 404 | `board_not_found` | Show an unavailable board. |
| 409 | `idempotency_conflict`, `replay_already_submitted`, `cursor_expired`, `username_taken` | Resolve the conflict. Never silently change a queued attempt. |
| 413 / 415 | `request_too_large`, `replay_too_large`, `scoring_chart_too_large`, `submission_too_large`, `multipart_required` | Respect the size limit and multipart format. |
| 422 | `scoring_chart_required` | Refresh song status. Only prepare a new upload after the provider confirms the missing requirement and no decision. |
| 422 | `eligibility_unresolved`, `score_out_of_range`, `verification_limit` | Keep the attempt local. No ranked decision was recorded. |
| 429 / 503 | `rate_limited`, `submission_in_progress`, `chart_unavailable`, `provider_unavailable` | Retry when marked retryable, respecting Retry-After. |
| 500 | `verification_failed`, `simulation_failed`, `incomplete_simulation`, `reference_failed` | Report the failure. Automatic retries of the same simulation are disabled. |

After a timeout or lost response, use bounded backoff and the same submission key. Never infer credit from a transport failure. Treat unknown application codes conservatively and preserve local play.
