# YARG provider API v1

**Phase 1 contract for review.** The [OpenAPI document](provider-v1.yaml) defines the public wire format for YARG, the website and custom providers. YARL implements discovery, song status, optional accounts and opt-in standings reads. The [loopback pilot](../README.md#ranked-submission-pilot) can issue ranked decisions for trusted test performances. Public uploads remain disabled. The [local verifier](replay-verification.md) uses the same upload path in development, accepts trusted files for analysis only and cannot issue a ranked decision.

## Connect to a provider

Treat the configured base URL, including any path prefix, as one destination. Append the paths below relative to that base. Use HTTPS outside loopback development. Keep credentials and queued attempts scoped to that destination. Never forward credentials or replays across origins on redirect. A custom provider's name, type and song metadata cannot give it the official provider's identity.

1. Fetch `GET /provider/info` without credentials. Require a successful v1 envelope with the declared capabilities and one active ruleset, replay version and engine version. Ignore additional response fields. Missing required fields or another API major make the provider incompatible. A timeout leaves its status unknown.
2. Fetch `GET /songs/{songHash}/status` with the 40-digit hexadecimal replay song checksum. Accept either case. An unknown song returns a successful status response. A malformed hash fails with `invalid_song_hash`.
3. Enable each action only when its gates pass. Refresh discovery and song status before a first upload. If a provider changes while an attempt is queued, keep the attempt with its original destination.

| Action | Required capabilities and checks |
| --- | --- |
| Inspect eligibility | Both mandatory endpoints work. No sign-in required. |
| Browse solo standings | `supportsLeaderboardRead` and an available board. |
| Browse bands | Also require `supportsBand`. |
| Sign in or update a profile | `supportsAccounts`. Registration additionally needs `supportsAccountRegistration`. |
| See my standings | Both read and account capabilities plus a valid session. |
| Submit | Account and replay upload capabilities, matching [versions and ruleset](versioning.md), eligible song, `submissionAllowed`, and a valid session for each linked participant. Bands also require band support. |

Use `songEligible` to check whether the hash appears in the provider's active catalog. YARL accepts only songs in the official catalog. An unknown hash returns `not_in_official_catalog` even when uploads are paused. A catalog song remains eligible during a pause, with `submissionAllowed: false` and `reasonCode: replay_upload_disabled`. When uploads are allowed the reason is null. The client must still check the attempt and account. A failed submission never removes a local score or replay.

For example, the default pilot understands bands and recognizes a catalog song, but has no published standings or public uploads. On that song the client can show “Official song” and keep local scores available. It should hide both online actions even when `supportsBand` and `songEligible` are true.

## Browse standings

The website uses the same public reads as the game. The following requests illustrate one solo board, the shared band board and the signed-in player's results.

```http
GET /leaderboards/song/0123456789abcdef0123456789abcdef01234567/solo?ruleset=official-default-v1&gameMode=FiveFretGuitar&instrument=FiveFretBass&difficulty=Expert
GET /leaderboards/song/0123456789abcdef0123456789abcdef01234567/band?ruleset=official-default-v1
GET /leaderboards/me/summary?ruleset=official-default-v1&songHash=0123456789abcdef0123456789abcdef01234567
```

Use case-sensitive YARG names for the gameplay mode, chart part and difficulty. For vocal modes include the effective `vocalSelection` even when there is a single microphone. A cooperative vocal part occupies one scoring slot. An unsupported combination returns `invalid_board`. An unknown song or unavailable ruleset returns `board_not_found`. A supported board without scores returns an empty page.

The proposed official standings show one best result per competitor. Solo ranks use descending points. Band ranks compare the exact ratio of total points including shared bonuses to the positive all-Expert reference. Compute display percentages without a cap. Preserve repeated parts and mixed difficulties in the ordered slots. A band's identity is the set of linked accounts and guest count. A guest has a null account. A band result confers no solo credit.

Equal results share competition rank (1, 1, 3). Keep an existing personal best on a tie. Break display ties by ordinal entry ID. A custom provider defines its own scoring rules and returns authoritative ranks in display order.

Request 1–100 entries with `limit` (default 25). Repeat the original filters with the opaque `nextCursor` until it is null. YARL keeps the same submission snapshot across pages. Display names may change. Each cursor lasts 15 minutes and is bound to its filters and, for personal reads, the signed-in account. A server restart or different query invalidates it. On `invalid_cursor` or `cursor_expired`, discard the partial sequence and restart. A personal summary contains the caller's solo and linked band standings, newest best first, then entry ID. Omit `songHash` for all songs under that ruleset.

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

Follow the [offline and guest decisions](ranked-replay-eligibility.md#offline-play-and-ownership). At song start, capture the destination, ruleset, consent and ordered account IDs, including guest positions. Queue only completed live attempts. Keep the original replay bytes and a single UUID for the submission.

At upload, resolve the current session for each linked account at that destination. Send one multipart `POST /submissions` with the UUID in `Idempotency-Key`. Send the original bytes as `replayFile` with type `application/octet-stream`, the `ruleset` and one `application/json` part named `participants`. Send participants first when practical so an invalid session can stop an upload early. The pilot accepts any part order, a replay up to 32 MiB and up to 1 KiB each for the ruleset and optional `gameVersion`. The optional `reqType` field accepts only `replayOnly`. The provider authenticates everyone through `participants`. Omit the `Authorization` header.

Solo play sends a one-element array. For Alice, a guest and Bob in replay slot order, send the following array.

```json
[
  { "accountId": "alice-id", "token": "<alice-session>" },
  null,
  { "accountId": "bob-id", "token": "<bob-session>" }
]
```

YARL checks up to 32 slots in one request. Keep the UTF-8 participants part within 16 KiB. Send only `accountId` and `token` for a linked slot. A missing field or duplicate JSON property returns `invalid_form`. All-guest rosters, duplicate accounts, a token belonging to a different account or a band on a solo-only provider return `invalid_claims`.

The provider checks every token against its account and requires current consent. Require exactly one entry per replay slot, at least one linked account and no repeated account IDs. Guests may repeat. Derive the chart, lineup and score from the catalog and replay. Credit the whole performance or none of it.

These tokens can be reused for other account actions. Keep them in the game's provider-specific session store. Exclude them from queued attempts, replay files, submission records, traces, logs and error responses. Disable request body logging for this route. Never forward a submission on redirect.

### Decisions and retries

If Bob's session expires, return HTTP 401 with `code: session_expired`. Identify every affected slot by its zero-based position in `errors`, for example `{"participants[2].token": ["session_expired"]}`. Hold the entire attempt until Bob signs in again. Retry with his new token in the same position. Never drop a linked participant, replace one with a guest or switch accounts. Stop on revoked consent.

Authenticate every linked account on every retry before returning a stored decision. Use the provider and submission key to identify retries. Bind the decision to the exact replay bytes, ruleset and ordered account IDs including guest positions. Reject changes under the same key with `idempotency_conflict`. Renewed tokens, multipart boundaries and optional game version diagnostics do not change the identity of a submission.

Return an identical retry's original decision before applying a newer version cutoff. Concurrent identical requests can receive `submission_in_progress`. In YARL the first final decision reserves the exact replay bytes across all accounts and rulesets. Another key returns HTTP 409 `replay_already_submitted` even if the first decision was a rejection. A failed verification without a decision leaves the key and bytes available for retry. This check cannot detect two different files describing the same performance.

A final HTTP 200 decision has `outcome` equal to `credited` or `rejected`. A credit returns whether the attempt set a new best and the competitor's standing at decision time. When `personalBest` is false, the standing describes the earlier best. Rank, points and slot ownership stay fixed on retry. Display names reflect the current profiles. For current rank, read the board again.

Failures before a final decision leave the submission key unused. A stale ruleset returns `ruleset_changed`. A roster length that disagrees with the decoded replay returns `invalid_claims` before simulation. An unresolved assessment, such as a missing Expert chart for a band, returns `eligibility_unresolved`. An internal failure computing that reference returns `reference_failed`. A completed assessment that fails competition rules returns `rejected` with stable reasons such as `score_or_stats_mismatch`. Store that decision without creating a standing. Only `credited` confirms credit.

YARL returns `verification_limit` when the deadline or working set watchdog stops a worker, or when the worker reports managed heap exhaustion. An abrupt exit without a known cause returns `verification_failed`. Both leave the attempt undecided. If the upload limit is full, YARL returns `rate_limited` before reading the body. If both workers are occupied, it returns `provider_unavailable` for requests that need simulation. An authenticated retry of an existing decision needs no worker.

## Handle failures

Successful JSON uses `{"success": true, "data": ...}`. Application errors use HTTP failure status and `application/problem+json`. Branch on `code` and `retryable`. Optional field errors and titles are diagnostic. The private verifier uses the same error convention.

| Status | Example codes | Client action |
| --- | --- | --- |
| 400 | `invalid_json`, `invalid_username`, `invalid_password`, `invalid_display_name`, `invalid_song_hash`, `invalid_board`, `invalid_cursor`, `invalid_form`, `replay_only_required`, `invalid_replay`, `unsupported_replay_version`, `unsupported_engine_version`, `not_in_official_catalog`, `invalid_speed`, `invalid_inputs`, `invalid_pause` | Correct the request or keep the attempt local. |
| 401 | `invalid_credentials`, `session_expired` | Authenticate the original accounts again. |
| 403 | `https_required`, `consent_revoked`, `invalid_claims`, `local_analysis_only`, `local_pilot_only`, `replay_upload_disabled` | Stop. Refresh availability before offering submission again. |
| 404 | `board_not_found` | Show an unavailable board. |
| 409 | `idempotency_conflict`, `replay_already_submitted`, `ruleset_changed`, `cursor_expired`, `username_taken` | Resolve the conflict. Never silently change a queued attempt. |
| 413 / 415 | `request_too_large`, `replay_too_large`, `multipart_required` | Respect the size limit and multipart format. |
| 422 | `eligibility_unresolved`, `score_out_of_range`, `verification_limit` | Keep the attempt local. No ranked decision was recorded. |
| 429 / 503 | `rate_limited`, `submission_in_progress`, `chart_unavailable`, `provider_unavailable` | Retry when marked retryable, respecting Retry-After. |
| 500 | `verification_failed`, `simulation_failed`, `incomplete_simulation`, `reference_failed` | Report the failure. Automatic retries of the same simulation are disabled. |

After a timeout or lost response, use bounded backoff and the same submission key. Never infer credit from a transport failure. Treat unknown application codes conservatively and preserve local play.
