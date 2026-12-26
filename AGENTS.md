# Working on YARL

YARL is a proposed leaderboard pilot for YARG. Distinguish tested behavior from proposed client policy and team approval. Use the [pilot rules](docs/ranked-replay-eligibility.md) and [version policy](docs/versioning.md) for current work. The [original audit](docs/history/eligibility-audit.md), [architecture review](docs/history/architecture-review.md) and [deferred recorder](docs/history/ranked-session-recording.md) are historical context.

- **Provider contract** — The server decides eligibility, rank and ordering. The game presents the returned results. Keep YARL's competition policy separate from the [shared contract](docs/provider-api.md). Check that another provider can use different presets, rank bands by points and award individual credit from a multiplayer replay.
- **Scoring changes** — Compare with the [scoring study](docs/phase-0.md). Record the exact YARG.Core revision alongside YARL. Engine version alone missed meaningful scoring changes during the pilot. Check missing references separately from differences in totals.
- **Replay compatibility** — Use fresh [Unity recordings](experiments/UnityValidation/README.md) against a native build from the same Core revision. A managed pass once hid a native MIDI loading problem. The pilot is undeployed. Keep code and active documentation focused on the current versions. Skip migration and compatibility work unless requested.
- **Official content** — Only the release team can supply trusted [catalog inputs](docs/official-catalog.md). Keep private song libraries, player recordings and credentials out of fixtures. Keep the pilot on loopback with trusted files.
- **Identity and retries** — Read the [offline and guest proposal](docs/ranked-replay-eligibility.md#offline-play-and-ownership) before changing who gets credit. Use the [glossary](GLOSSARY.md) when a slot, a person and a competitor might be confused.

Keep durable context about intent, evidence and tradeoffs. Leave implementation inventories and command lists in their original sources.
