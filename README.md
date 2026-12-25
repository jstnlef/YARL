# YARL

YARL is the official leaderboard pilot for YARG. The first question was whether a provider could reproduce a performance from an ordinary game replay and trusted chart data. [Phase 0 findings](docs/phase-0.md) cover the evidence, limits and outstanding official release rehearsal.

## Phase 1

The [provider API contract](docs/provider-api.md) defines the shared game and website protocol. The [OpenAPI document](docs/provider-v1.yaml) describes the capability gates. YARL enables discovery and song status by default. Use a fresh pilot database when testing schema changes.

Use the [version policy](docs/versioning.md) to decide which replays to accept and when standings can carry over. The [official pilot decisions](docs/ranked-replay-eligibility.md) cover scoring, offline play and guest attribution. The [glossary](GLOSSARY.md) distinguishes a gameplay slot from a person seeking credit. The [architecture review](docs/architecture-review.md) records earlier design proposals.

### Standings pilot

Start with SQLite for a single host. Revisit the choice with the team if deployment requires multiple writers on different hosts. Set `Leaderboards__StandingsDatabase` to a dedicated file in an existing writable directory to opt in. Keep the SQLite native library alongside the published executable. The local replay verifier never awards credit, even with a database configured.

Set `Leaderboards__Provider__Capabilities__SupportsLeaderboardRead=true` to serve [song boards](docs/provider-api.md) from the database. The band capability controls the shared band board. Enable accounts for signed-in personal summaries. Reads can remain available while uploads are paused.

The [standings benchmark](experiments/Standings/README.md) covers the storage and latency tradeoff.

Preserve submission history in order. A retry must show the standing the player earned at the time, even after a later personal best. Pagination relies on the same history. Before adding moderation or retention policies, decide how removals affect those earlier decisions and pages. A final decision reserves those exact replay bytes across all rulesets at this provider, including after a rejection.

### Account pilot

Use a fresh SQLite file for each provider and synthetic credentials on loopback. Set `Leaderboards__StandingsDatabase` as above and `Leaderboards__Provider__Capabilities__SupportsAccounts=true` to enable sessions. Set `Leaderboards__Provider__Capabilities__SupportsAccountRegistration=true` to allow sign-ups. Closing registration leaves existing accounts and sessions usable. Both switches default to off.

Use HTTPS for accounts. Plain HTTP is accepted only on loopback in Development. Keep account requests, responses and authorization headers out of logs. The database stores password hashes and session token digests. Protect the file, its WAL and backups accordingly. See the [account contract](docs/provider-api.md#authenticate-and-submit) for pilot limits. Enabling accounts does not enable ranked uploads.

### Ranked submission pilot

Use a disposable database and trusted synthetic performances only. Keep the server on loopback, outside any reverse proxy. A test submission assumes live completion and consent from every linked participant. Standard replays cannot establish either fact. Do not use these standings for public credit.

To exercise the [ranked contract](docs/provider-api.md#one-request-for-solo-and-band-play), enable accounts as above, use `ASPNETCORE_ENVIRONMENT=Development`, set `Leaderboards__OfficialSongCatalog__ReleaseDirectories__0` to an [imported release](docs/official-catalog.md), and set `Leaderboards__Provider__Capabilities__SupportsReplayUpload=true`. Leave `Leaderboards__EnableReplayVerification` off and the development song allowlist empty. The two modes share `POST /submissions`. Running them separately keeps a local analysis from creating a ranked decision.

Keep the published YARL executable beside its dependencies. Ranked verification starts a fresh copy for each simulation. The pilot allows four concurrent uploads and two workers. Each worker has a 30-second deadline, a 256 MiB managed heap limit and a 512 MiB working set watchdog. The watchdog samples memory and can miss short spikes. Workers run under the service account, so process separation alone is insufficient for untrusted files.

## Reproducing the evidence

Use the [Unity experiment](experiments/UnityValidation/README.md) for synthetic recordings or the [local verification guide](docs/replay-verification.md) for a trusted file. The [catalog guide](docs/official-catalog.md) describes the handoff from the release team. Keep private player recordings and song exports outside the repository.
