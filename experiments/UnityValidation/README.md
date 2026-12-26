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
  -logFile "$YARL_UNITY_OUTPUT/unity.log"
dotnet publish ../../YARL -c Release -r osx-arm64 -p:PublishAot=true -o "$YARL_UNITY_OUTPUT/server"
python3 verify.py "$YARL_UNITY_OUTPUT/server/YARL" "$YARL_UNITY_OUTPUT"
```

The driver waits for a loopback address, checks the test catalog release, sends each saved replay and its complete scoring chart together as multipart data and compares each player's points and bonus, the band score, replay eligibility, overall eligibility and the exact Expert reference and normalized percentage. Any mismatch makes the driver exit nonzero. The synthetic profile is only for this isolated test.

## Coverage and limits

The test injects timed guitar, drum, keyboard and vocal inputs through `BasePlayer.OnGameInput` on inactive Unity objects. It calls the unison handler and player engine updates directly, samples the same player score and bonus properties used by gameplay, then calls `GameManager.SaveReplay`. Each case uses fresh engines. The instruments case pairs five-fret guitar with native six-fret guitar and Pro Drums. It checks individual points (200, 150, 180) and bonuses (0, 50, 60) for a total of 640. The calibration and pause cases use duplicate guitar parts. Pause records are supplied directly. No hardware input, scene transitions, pause UI, audio synchronization or local database writes are exercised.

The second chart uses gameplay markers for five-lane Keys, Pro Keys and unpitched vocal phrases. It adds eight cases to the original nine.

- Five-lane Keys hits a chord during the Big Rock Ending and another in the finale. Completing the finale scores 500 including a 300-point coda bonus. Skipping the finale scores 100 and forfeits the bonus.
- Pro Keys ends with a glissando chord resolved by one press. The band reference also runs the bot through this chord.
- Solo vocals, two-microphone harmonies and a single microphone selecting HARM2 each score 2,000. The test checks the saved selection and microphone count.
- The mixed band combines Hard Keys, Expert Pro Keys and Medium harmonies. Its 1,660 points normalize against the same 2,860-point reference as the all-Expert control. The control changes only difficulty and the live update rate.

The Unity tests assert that the decoded v22 frames retain each player’s signed input calibration, then run ReplayAnalyzer at 30, 60, 120 and 144 FPS using both a fresh chart load and the scoring data exported from the live chart. Each scenario saves the complete scoring chart as `scoring.bin` for cross-runtime checks. No values are patched after loading. The HTTP check uses both original Unity files. A passing Unity suite alone does not establish server parity.

In the mixed-calibration guitar cases the last note is at 3 seconds and both players activate Star Power at 2.99 seconds of input time. One has 25 ms input calibration, the other has zero. The calibrated player's last input is stored at 2.975 seconds. Without the per-player offset, replay analysis places it before the other player's activation. The extended cases let Star Power expire to separate timing statistics at song end from points awarded at the last note.

## Phase 1 loopback rehearsal

A separate ranked run used the 17 existing Unity files with the changes that became YARL `f6c28fd` (based on `dccf399`), Core `442015c74c5466b0180a2f95242df494f90a9961` and .NET 11.0.1 Native AOT on macOS arm64. The analysis driver above reproduced every total. For the ranked run, a synthetic account claimed the first slot and the other slots were guests. Sixteen attempts earned credit. The excessive-pause case received a final rejection. All nine personal bests agreed with the song boards and song-filtered personal summaries. Retrying each request with reordered multipart fields returned its original decision.

A worker that exited before replying left the API responsive and the database empty. Retrying with the same key after restoring the worker earned credit. Switching from the two-song release to a one-song release excluded the removed song. Restoring the original directory restored its manifest digest. The retained band case scored 600 including 200 shared points against a 700-point reference throughout.

These checks used trusted synthetic performances. They do not establish consent, song completion or the provenance of an official release. The [first official rehearsal](../../docs/official-catalog.md#first-official-rehearsal) still needs the release team's matching profile and chart export.
