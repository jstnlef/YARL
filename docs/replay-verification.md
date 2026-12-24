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
- HTTP 200 means analysis completed. Check `data.scoreVerified` for the result. Core's per-frame comparison, each recorded player total and the recorded band total must agree with simulation. Slots follow replay order, including duplicate parts. The band total is the raw sum, before any leaderboard normalization.
- The pilot marks observed violations `ineligible`. Otherwise eligibility remains `indeterminate`. A replay cannot establish account ownership, participation history or normal completion. The pilot checks the default preset ID and compares effective parameters for 100% five-fret guitar and bass tracks in guitar or ProKeys mode. Other 100% configurations report `parameters_unchecked`.
- The prototype limits files to 32 MiB, duration to four hours and rosters to 32 frames. It runs Core in-process. Use trusted files only, keep it on loopback and do not proxy it. A public service needs bounded parsing of internal record counts and isolated validation with resource limits.
