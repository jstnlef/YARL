# YARL

YARL is a proposed leaderboard pilot for [YARG](https://github.com/YARC-Official/YARG). The .NET 11 service verifies performances against a trusted release manifest and serves solo and band standings over HTTP. It runs locally and uses the same scoring engine as the game.

## How a score reaches the board

Each submission includes the replay and the complete scoring chart for one song. YARL checks the chart against the digest in the release manifest, then uses [YARG.Core](https://github.com/YARC-Official/YARG.Core) to play back the recorded inputs. It compares each player's points and shared bonuses with the replay. Checking each player matters because two scoring errors can cancel out in the band total.

In ranked mode, YARL authenticates each linked account, checks the performance against the pilot rules and records the decision in SQLite. Each board shows one best result per competitor. Retrying a submission returns the original decision, even if the standings have changed since then.

- **Solo** players compete on points for the same song, gameplay mode, chart part and difficulty. For example, playing a guitar chart on keys puts the score on a separate board from playing it on guitar.
- **Bands** share one board per song. YARL compares the band's total with an Expert bot performance using the same parts. Repeated instruments and guests count toward both totals. Only linked players receive credit.

Players can opt in to [public replay downloads](docs/provider-api.md#replay-downloads). YARL keeps a recording only while it holds the competitor’s best score. Everyone in a band must have a linked account and opt in. YARL discards the scoring chart after the request.

A band in the [Unity tests](experiments/UnityValidation/README.md) scored 1,660 points on Hard Keys, Expert Pro Keys and Medium harmonies. The Expert reference scored 2,860, giving the band **58.04%**. A band can beat the reference, so the percentage has no upper cap.

## Running the pilot

[Run YARL locally](docs/local-pilot.md) with two synthetic charts. You can browse boards without signing in, analyze a replay without recording a score, or enable accounts and test ranked submissions.

**Keep the pilot on loopback with trusted files.** The standings are local test results. A replay can reproduce a score without proving who played, whether the song finished live or whether everyone agreed to submit. Ranked tests assume completion and consent.

## Documentation

| Topic | Guide |
| --- | --- |
| Connecting a client | [Provider API v1](docs/provider-api.md) · [OpenAPI schema](docs/provider-v1.yaml) |
| Scoring, guests and offline play | [Pilot rules](docs/ranked-replay-eligibility.md) · [Glossary](GLOSSARY.md) |
| Suspected cheating and disputed scores | [Score integrity and moderation proposal](docs/score-integrity.md) |
| Comparing releases | [Chart catalog](docs/official-catalog.md) · [Version policy](docs/versioning.md) · [BTrack audit](docs/btrack-audit.md) |
| Test results and limitations | [Scoring study](docs/phase-0.md) · [Unity replays](experiments/UnityValidation/README.md) · [Standings benchmarks](experiments/Standings/README.md) |
