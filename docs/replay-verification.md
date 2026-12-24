# Phase 0 replay verification

Use a trusted local YARG recording and a server-controlled song folder. The development endpoint accepts one standard replay and returns an analysis. It does not create an account, claim a score, store the replay, deduplicate submissions or publish a ranking. The provider keeps advertising ranked uploads as disabled.

## Run locally

Use .NET 11 and a sibling YARG.Core checkout with Native AOT replay support (tested at `0d3373dd`). Override the path with `-p:CoreProject=/absolute/path/to/YARG.Core.csproj` if necessary. Run from the YARL repository root.

```sh
dotnet test YARL.Tests
dotnet publish YARL -c Release -r osx-arm64 -p:PublishAot=true -o /tmp/yarl-native
cd /tmp/yarl-native
export ASPNETCORE_ENVIRONMENT=Development
export Leaderboards__EnableReplayVerification=true
export Leaderboards__OfficialSongCatalog__ChartDirectory="/absolute/path/to/curated/songs"
export Leaderboards__OfficialSongCatalog__Songs__0__SongHash="replace-with-the-40-digit-chart-hash"
export Leaderboards__OfficialSongCatalog__Songs__0__DisplayName="Test Song"
./YARL --urls http://127.0.0.1:5080
```

Use your platform's runtime identifier. Pass `-p:PublishAot=true` explicitly so Core also targets .NET 11. The .NET Standard fallback can fail when loading MIDI in a native binary. Native compiler warnings are errors for this reason.

The catalog directory must contain songs readable by Core's scanner, including the normal song files and metadata. Keep the directory immutable during a run. Restart after updating it. Only configured hashes with a matching scanned entry can be analyzed. The supplied example catalog entry is a placeholder. Use additional indexed entries for more songs.

From another terminal, run

```sh
curl -F reqType=replayOnly -F 'replayFile=@/absolute/path/to/song.replay' \
  http://127.0.0.1:5080/replay/register
```

## Interpret the result

- Only the exact replay format and scoring engine versions of the linked Core build are accepted (currently 21 and 10). Both older and newer versions return HTTP 400 with `unsupported_replay_version` or `unsupported_engine_version` before chart lookup. No historical backfill is planned. Matching version fields alone cannot prove when a performance occurred.
- HTTP 400 reports a malformed or unsupported submission, unknown song, unavailable chart or failed simulation. No chart files are accepted from the uploader.
- HTTP 200 means analysis completed. Check `data.scoreVerified` for the result. Core's per-frame comparison, player summary scores, individual band bonuses and replay header must all agree with simulation. Slots follow replay order, including duplicate parts.
- The pilot marks observed violations `ineligible`. Otherwise eligibility remains `indeterminate`. A replay cannot establish account ownership, participation history or normal completion. The pilot checks the default preset ID and compares effective parameters for 100% five-fret guitar and bass tracks in guitar or ProKeys mode, plus standard four-lane drums. Other 100% configurations report `parameters_unchecked`.
- The prototype limits files to 32 MiB, duration to four hours and rosters to 32 frames. It runs Core in-process. Use trusted files only, keep it on loopback and do not proxy it. A public service needs bounded parsing of internal record counts and isolated validation with resource limits.

## Band scores

YARG writes the sum of individual scores into the replay header. YARL checks `replayHeaderScore` against `calculatedPlayerTotal`, then adds the simulated `bandBonusScore` once to obtain `calculatedBandScore`, the score shown in gameplay. Each slot's `recordedBandBonus` must equal its `calculatedBandBonus` even if differences cancel across players. A coda bonus contributes to the player summary and simulated total but has no separate serialized frame field.

For verified bands passing the supported settings checks, YARL simulates a default Expert bot for every slot at 100% speed with No Fail and 60 updates per second. It sorts slots by instrument and mode and keeps repeated parts. The pilot recomputes this reference per request. The uncapped `normalizedBandPercent` equals 100 times `calculatedBandScore` divided by `expertReferenceScore`. These fields are null for solo play, failed checks or an unavailable reference. No result grants ranking eligibility.

In the two-guitar test each player earns 200 personal points and 100 bonus points. The header records 400, the band scores 600 and the Expert reference scores 700, yielding 85.71%.
