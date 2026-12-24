# Working on YARL

The current milestone is the review between Phase 0 and Phase 1. Treat [architecture suggestions](docs/architecture-review.md) as proposals. The [official pilot decisions](docs/ranked-replay-eligibility.md) take precedence over the original Discord proposal, the historical audit and the deferred recorder design.

- **Scoring changes** — Compare with the [Phase 0 evidence](docs/phase-0.md). Record the exact YARG.Core revision alongside YARL. Engine version alone missed meaningful scoring changes during the pilot. Check missing references separately from differences in totals.
- **Replay compatibility** — Use fresh [Unity recordings](experiments/UnityValidation/README.md) against a native build from the same Core revision. A managed pass once hid a native MIDI loading problem. Older recordings are diagnostic material. Launch has no backfill.
- **Official content** — Only the release team can supply trusted [catalog inputs](docs/official-catalog.md). Keep private song libraries, player recordings and credentials out of fixtures. Keep the prototype on loopback with trusted files.
- **Identity and retries** — Read the [offline and guest decisions](docs/ranked-replay-eligibility.md#offline-play-and-ownership) before changing who gets credit. Use the [glossary](GLOSSARY.md) when a slot, a person and a competitor might be confused.

Keep durable context about intent, evidence and tradeoffs. Leave implementation inventories and command lists in their original sources.
