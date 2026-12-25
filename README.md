# YARL

YARL is the official leaderboard pilot for YARG. The first question was whether a provider could reproduce a performance from an ordinary game replay and trusted chart data. [Phase 0 findings](docs/phase-0.md) cover the evidence, limits and outstanding official release rehearsal.

## Phase 1

The [provider API contract](docs/provider-api.md) defines the shared game and website protocol. The [OpenAPI document](docs/provider-v1.yaml) includes proposed operations gated by capabilities. YARL currently serves discovery and song status publicly.

Use the [version policy](docs/versioning.md) to decide which replays to accept and when standings can carry over. The [official pilot decisions](docs/ranked-replay-eligibility.md) cover scoring, offline play and guest attribution. The [glossary](GLOSSARY.md) distinguishes a gameplay slot from a person seeking credit. The [architecture review](docs/architecture-review.md) records earlier design proposals.

### Standings pilot

Start with SQLite for a single host. Revisit the choice with the team if deployment requires multiple writers on different hosts. Set `Leaderboards__StandingsDatabase` to a dedicated file in an existing writable directory to opt in. Keep the SQLite native library alongside the published executable. The local replay verifier never awards credit, even with a database configured.

The [standings benchmark](experiments/Standings/README.md) covers the storage and latency tradeoff.

Preserve submission history in order. A retry must show the standing the player earned at the time, even after a later personal best. Pagination relies on the same history. Before adding moderation or retention policies, decide how removals affect those earlier decisions and pages. Keep replay reuse policy separate from retry identity.

## Reproducing the evidence

Use the [Unity experiment](experiments/UnityValidation/README.md) for synthetic recordings or the [local verification guide](docs/replay-verification.md) for a trusted file. The [catalog guide](docs/official-catalog.md) describes the handoff from the release team. Keep private player recordings and song exports outside the repository.
