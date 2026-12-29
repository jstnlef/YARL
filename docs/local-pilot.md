# Run YARL locally

Use a disposable directory, synthetic accounts and trusted files. Bind to loopback and keep the pilot outside reverse proxies. The examples use a POSIX shell on Apple silicon. Replace `osx-arm64` with your runtime identifier on other platforms.

## Build the service

Start in the YARL repository root with the .NET 11 SDK, native build tools, Python 3 and a compatible YARG.Core checkout at `../YARG.Core`. Use the same Core revision as YARG’s submodule, currently `874425d0c21fc2f836a0d2955ef597ef02f9c0fa`. For a different checkout, add `-p:CoreProject=/absolute/path/to/YARG.Core.csproj` to both .NET commands.

```sh
pilot=$(mktemp -d)
dotnet test YARL.Tests/YARL.Tests.csproj -c Release
dotnet publish YARL -c Release -r osx-arm64 -p:PublishAot=true -o "$pilot/server"
```

Pass `PublishAot` explicitly so Core also targets .NET 11. The .NET Standard fallback caused a MIDI loading failure that managed tests missed. Keep the executable and its dependencies together, including the native SQLite library.

## Prepare two test songs

The synthetic fixtures need no game installation or release-team access. Use a fresh directory each time. The importer refuses to overwrite an existing release.

```sh
python3 experiments/UnityValidation/prepare.py "$pilot"
"$pilot/server/YARL" catalog import experiments/UnityValidation/profile.json yarg "$pilot/charts" "$pilot/release"
export Leaderboards__OfficialSongCatalog__ReleaseDirectories__0="$pilot/release"
export ASPNETCORE_ENVIRONMENT=Development
```

Expect two songs from `unity-test-2`. The [catalog guide](official-catalog.md) covers the separate process for a trusted release export.

## Browse without an account

Start the server in that shell. These settings enable board reads against a new SQLite file. Uploads and accounts stay off.

```sh
export Leaderboards__StandingsDatabase="$pilot/standings.sqlite"
export Leaderboards__Provider__Capabilities__SupportsLeaderboardRead=true
"$pilot/server/YARL" --urls http://127.0.0.1:5080
```

In another terminal, check discovery, the included guitar chart and its Expert board.

```sh
base=http://127.0.0.1:5080
song=8fb221dbbe1f3206663e695520ed1b988e0e2a89
curl -fsS "$base/provider/info"
curl -fsS "$base/songs/$song/status"
curl -fsS "$base/leaderboards/song/$song/solo?gameMode=FiveFretGuitar&instrument=FiveFretGuitar&difficulty=Expert"
```

The default display name `YARG Official` is a test value. It does not establish endorsement by the YARG team.

Expect `supportsLeaderboardRead: true`, then `songEligible: true` with `submissionAllowed: false`, then an empty `entries` array. This is a valid board with no scores. An unknown chart instead returns `board_not_found` on the board request.

## Analyze a replay

Stop the server with Ctrl+C. In the original shell, choose one of the following modes. Both use `POST /submissions` and the server rejects a configuration that enables both. The flags below apply to one process at a time.

```sh
Leaderboards__EnableReplayVerification=true \
  "$pilot/server/YARL" --urls http://127.0.0.1:5080
```

In the second terminal, use a trusted recording for a chart in this release. The [Unity experiment](../experiments/UnityValidation/README.md) produces each recording and its matching `scoring.bin`. Omit account credentials and submission keys.

```sh
curl -fsS -F 'replayFile=@/absolute/path/to/song.replay' \
  -F 'scoringChart=@/absolute/path/to/scoring.bin;type=application/octet-stream' \
  http://127.0.0.1:5080/submissions
```

Analysis never records a standing. `scoreVerified` answers whether playback agreed with the recording. `replayEligibility` covers the rules the file can establish. Even when both checks pass, overall `eligibility` remains `indeterminate` because the recording cannot prove ownership or completion.

The server needs only the imported manifest. A metadata-only entry allows browsing but cannot authorize verification. A chart digest mismatch leaves the attempt undecided.

## Test ranked submissions

Stop any running server and use the same shell and imported release. Leave the development song allowlist empty.

```sh
Leaderboards__Provider__Capabilities__SupportsAccounts=true \
Leaderboards__Provider__Capabilities__SupportsAccountRegistration=true \
Leaderboards__Provider__Capabilities__SupportsReplayUpload=true \
  "$pilot/server/YARL" --urls http://127.0.0.1:5080
```

Follow the [account and submission contract](provider-api.md#authenticate-and-submit) with synthetic credentials. Ranked tests assume live completion and consent from everyone seeking credit. Keep request bodies, credentials and tokens out of logs. Use HTTPS for accounts except on the Development loopback address.

To test downloads, enable both leaderboard reads and ranked submissions. Use a fresh performance from a linked account with replay sharing enabled. Open the new best in the music library leaderboard and select **Download Replay**. The recording appears in **History → Imported Replays**. A band with a guest should still rank without a download link.

A fresh worker handles each simulation. The pilot allows four concurrent uploads and two workers. Each worker has a 30-second deadline, a 256 MiB managed heap limit and a 512 MiB working set watchdog. Sampling can miss short spikes. Workers run under the service account, so keep untrusted files out of the pilot.

SQLite keeps the pilot on one host. Use a separate file for each provider and start fresh after schema changes. Protect the database, its write-ahead log and backups. To browse existing results with uploads paused, restart with the [read settings](#browse-without-an-account) and the same database and catalog.

## Diagnose score differences

When diagnosing a band mismatch, keep three conventions in mind.

- The replay header includes personal points and shared bonuses. Verify the total and each player’s share independently.
- A coda award contributes to personal points but has no separate serialized frame field. Check the player summary and the simulated total before blaming playback.
- Unity has already adjusted the input timestamps for calibration. Applying the offset a second time can move a note across a shared Star Power activation. Use the [mixed-calibration cases](../experiments/UnityValidation/README.md) to distinguish a clock error from an arithmetic one.
