# Phase 0 replay verification

Use trusted local recordings only. Keep the verifier on loopback and outside any reverse proxy. File size alone cannot bound allocations during decoding. These instructions are for a local comparison with gameplay.

## Run locally

Use .NET 11 and a sibling YARG.Core checkout matching the [Phase 0 baseline](phase-0.md) or a compatible descendant. Override the path with `-p:CoreProject=/absolute/path/to/YARG.Core.csproj` if necessary. Run from the YARL repository root.

```sh
dotnet test YARL.Tests
dotnet publish YARL -c Release -r osx-arm64 -p:PublishAot=true -o /tmp/yarl-native
cd /tmp/yarl-native
export ASPNETCORE_ENVIRONMENT=Development
export Leaderboards__EnableReplayVerification=true
export Leaderboards__OfficialSongCatalog__ReleaseDirectories__0="/absolute/path/to/imported/release"
./YARL --urls http://127.0.0.1:5080
```

Use your platform's runtime identifier. Pass `-p:PublishAot=true` explicitly so Core also targets .NET 11. The .NET Standard fallback can fail when loading MIDI in a native binary. Native compiler warnings are errors for this reason.

Import the [trusted release](official-catalog.md) before starting the server. The default catalog is empty. For isolated tests, `ChartDirectory` and an explicit `Songs` allowlist still support a local game library through Core's ordinary scanner.

From another terminal, run

```sh
curl -F reqType=replayOnly -F 'replayFile=@/absolute/path/to/song.replay' \
  http://127.0.0.1:5080/replay/register
```

## Interpreting a result

A successful request can still describe an ineligible performance. Use the [three policy questions](ranked-replay-eligibility.md#what-we-can-claim) when interpreting a result. An unavailable reference deserves its own investigation even if the raw score matches. A negative miss count once hid behind two identical band totals.

When diagnosing a band mismatch, keep three conventions in mind.

- A replay header represents the players' personal points. The gameplay total also includes shared bonuses. Comparing the header directly with the score screen creates a false mismatch.
- A coda award contributes to personal points but has no separate serialized frame field. Check the player summary and the simulated total before blaming playback.
- Unity has already adjusted the input timestamps for calibration. Applying the offset a second time can move a note across a shared Star Power activation. Use the [mixed-calibration cases](../experiments/UnityValidation/README.md) to distinguish a clock error from an arithmetic one.
