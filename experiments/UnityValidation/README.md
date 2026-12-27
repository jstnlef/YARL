# Unity replay validation

This experiment runs Unity EditMode tests against YARG gameplay components and submits the resulting files to an isolated local Native AOT YARL process. Use a disposable copy of YARG with shared gameplay parameter creation and a YARG.Core build with `ScoringChartIO` v1. Build the server against the same Core revision. Because gameplay and verification now share the preset factory, compare the per-player scores and bonuses in each scenario’s `live.csv` with a known-good run when changing defaults. No session recorder, controller, game audio, existing scores or official setlist are needed.

## Run on macOS

From this directory, set `project` to the absolute path of the disposable YARG copy. Use a fresh output folder each run. The preparation script stages both charts under the output directory. Empty audio markers satisfy the Unity library scanner. The importer generates a manifest from those charts and INI files. Only the manifest goes to the server.

```sh
set -e
project=/absolute/path/to/disposable/YARG
export YARL_UNITY_OUTPUT="$(mktemp -d)"
python3 prepare.py "$YARL_UNITY_OUTPUT"
cp UnityReplayTests.cs "$project/Assets/Tests/EditMode/"
/Applications/Unity/Hub/Editor/6000.3.5f2/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$project" -runTests -testPlatform EditMode \
  -assemblyNames YARG.EditModeTests -testResults "$YARL_UNITY_OUTPUT/results.xml" \
  -logFile "$YARL_UNITY_OUTPUT/unity.log" -offline -persistent-data-path "$YARL_UNITY_OUTPUT/game"
dotnet publish ../../YARL -c Release -r osx-arm64 -p:PublishAot=true -o "$YARL_UNITY_OUTPUT/server"
python3 verify.py "$YARL_UNITY_OUTPUT/server/YARL" "$YARL_UNITY_OUTPUT"
```

The driver waits for a loopback address, checks the test catalog release, sends each saved replay and its complete scoring chart together as multipart data and compares each player's points and bonus, the band score, replay eligibility, overall eligibility and the exact Expert reference and normalized percentage. Any mismatch makes the driver exit nonzero. The synthetic profile is only for this isolated test.

## Check the Unity provider client

After the replay run, use the same recordings and native executable with a disposable YARG checkout that includes the leaderboard client. Keep the editor closed on that checkout while running this command.

```sh
cp UnityReplayTests.cs UnityProviderTests.cs "$project/Assets/Tests/EditMode/"
python3 -B providers.py "$YARL_UNITY_OUTPUT/server/YARL" "$YARL_UNITY_OUTPUT" \
  /Applications/Unity/Hub/Editor/6000.3.5f2/Unity.app/Contents/MacOS/Unity "$project"
```

The driver starts two providers on ephemeral loopback ports. The Unity client registers a disposable account and submits solo and band guitar recordings to YARL. It checks a guest slot, an excessive-pause rejection, a retry after signing back in and a duplicate under a new key. A separate band test revokes one of two linked sessions and checks that neither player receives credit until that participant signs back in. The tests compare credited entries with public and personal standings. The client downloads the published solo best from YARL, verifies its song and compares the recording byte for byte with the Unity original. The guest band stays private.

The offline test plays one two-person guitar performance for both providers. YARL has two linked accounts. The community provider sees one of the same players as a guest, so it needs a separate confirmation. The test saves the game’s SQLite scores and replay, then reopens settings and the submission queue before sending anything.

- YARL holds the band after one session is revoked. Renewing just that session lets the normal queue worker submit the band for 600 points against a 700-point Expert reference.
- The community fixture disconnects halfway through the first upload and halfway through the second response, after awarding credit. It requires the same key on all three attempts and checks both complete uploads against the original files. The final receipt awards 600 raw band points, credits 200 solo points and declines individual credit for the guest.
- The test reopens submission history and the local database after recovery. Both provider decisions must survive, with one local performance, two player records and a readable replay matching the original checksum.

The second provider also serves the keyboard and vocal chart under a URL prefix. YARL has no catalog entry for that chart. The same recording earns 2,860 raw band points and 360 solo Pro Keys points on a separate preset. This checks that the client accepts the provider’s decisions without applying the pilot’s rules locally.

The client also downloads a replay from the second provider. A redirect must leave the other provider and the local replay usable. The driver writes `providers.xml` and `providers.log` under `YARL_UNITY_OUTPUT`. The servers and temporary database last only for the run. The test calls the game’s consent handler directly and simulates offline play by leaving the sender stopped. It reloads the saved state within one Unity process, using an in-memory credential store. It does not drive menus or test a shipped game build.

## Coverage and limits

The test injects timed guitar, drum, keyboard and vocal inputs through `BasePlayer.OnGameInput` on inactive Unity objects. It calls the unison handler and player engine updates directly, samples the same player score and bonus properties used by gameplay, then calls `GameManager.SaveReplay`. Each case uses fresh engines. The instruments case pairs five-fret guitar with native six-fret guitar and Pro Drums. It checks individual points (200, 150, 180) and bonuses (0, 50, 60) for a total of 640. The calibration and pause cases use duplicate guitar parts. Pause records are supplied directly. The recordings use synthetic input and skip scene transitions, pause UI and audio synchronization.

The second chart uses gameplay markers for five-lane Keys, Pro Keys and unpitched vocal phrases. It adds ten cases to the original nine.

- Five-lane Keys hits a chord during the Big Rock Ending and another in the finale. Completing the finale scores 500 including a 300-point coda bonus. Skipping the finale scores 100 and forfeits the bonus.
- Pro Keys ends with a glissando chord resolved by one press. The band reference also runs the bot through this chord.
- Solo vocals, two-microphone harmonies and a single microphone selecting HARM2 each score 2,000. The test checks the saved selection and microphone count.
- Censored solo and band recordings omit a marked phrase from gameplay while the submitted chart retains it. The band singer also disables voice activation for Star Power. Pro Keys and vocals together score 2,360 against a 2,360-point Expert reference.
- The mixed band combines Hard Keys, Expert Pro Keys and Medium harmonies. Its 1,660 points normalize against the same 2,860-point reference as the all-Expert control. The control changes only difficulty and the live update rate.

The Unity tests check the replay and engine versions, each player’s signed input calibration and the full band score in the header. They run ReplayAnalyzer at 30, 60, 120 and 144 FPS using both a fresh chart load and the scoring data exported from the live chart. Each scenario saves the complete scoring chart as `scoring.bin` for cross-runtime checks. No values are patched after loading. The HTTP check uses both original Unity files. A passing Unity suite alone does not establish server parity.

In the mixed-calibration guitar cases the last note is at 3 seconds and both players activate Star Power at 2.99 seconds of input time. One has 25 ms input calibration, the other has zero. The calibrated player's last input is stored at 2.975 seconds. Without the per-player offset, replay analysis places it before the other player's activation. The extended cases let Star Power expire to separate timing statistics at song end from points awarded at the last note.

## Ranked loopback check

All 19 fresh Unity recordings matched the Native AOT verifier using the [pilot Core revision](../../docs/local-pilot.md#build-the-service). The duplicate-guitar band scored 600 points, including 200 shared points, against a 700-point Expert reference. The replay header and simulated band score both contained the full 600 points.

A synthetic account claimed the first slot and the remaining slots were guests. Eighteen submissions earned credit. The excessive-pause case was rejected. Retrying each request with the multipart fields reordered returned the original decision.

These checks use trusted synthetic performances. They cannot establish consent, song completion or the provenance of an official release. The [first official rehearsal](../../docs/official-catalog.md#first-official-rehearsal) still needs the release team's matching profile and chart export.
