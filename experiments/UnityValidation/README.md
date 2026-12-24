# Unity replay validation

This experiment runs Unity EditMode tests against YARG gameplay components and submits the resulting files to an isolated local Native AOT YARL process. Use a disposable Unity project copy with the YARG.Core submodule at replay v22 (`7b33e8a9`). Build the server against Core with both chart-only loading and replay v22 (`5f911ad3`). No session recorder, controller, game audio, existing scores or official setlist are needed.

## Run on macOS

From this directory, set `project` to the absolute path of the disposable YARG copy. Use a fresh output folder each run. The empty audio marker only satisfies the Unity library scanner. The server imports the chart and INI directly from this experiment.

```sh
set -e
project=/absolute/path/to/disposable/YARG
export YARL_UNITY_OUTPUT="$(mktemp -d)"
cp -R song "$YARL_UNITY_OUTPUT/"
touch "$YARL_UNITY_OUTPUT/song/song.ogg"
cp UnityReplayTests.cs "$project/Assets/Tests/EditMode/"
/Applications/Unity/Hub/Editor/6000.3.5f2/Unity.app/Contents/MacOS/Unity \
  -batchmode -nographics -projectPath "$project" -runTests -testPlatform EditMode \
  -assemblyNames YARG.EditModeTests -testResults "$YARL_UNITY_OUTPUT/results.xml" \
  -logFile "$YARL_UNITY_OUTPUT/unity.log"
dotnet publish ../../YARL -c Release -r osx-arm64 -p:PublishAot=true -o "$YARL_UNITY_OUTPUT/server"
python3 verify.py "$YARL_UNITY_OUTPUT/server/YARL" "$YARL_UNITY_OUTPUT"
```

The driver waits for a loopback address, checks the test catalog release, sends each saved replay as multipart data and compares each player's points and bonus, the band score, replay eligibility, overall eligibility and normalization availability. Any mismatch makes the driver exit nonzero. The synthetic profile is only for this isolated test.

## Coverage and limits

The test injects timed five-fret inputs through `BasePlayer.OnGameInput` on inactive Unity objects. It calls the unison handler and player engine updates directly, samples the same player score and bonus properties used by gameplay, then calls `GameManager.SaveReplay`. Each case uses a fresh engine and duplicate guitar parts for bands. Pause records are supplied directly. No hardware input, scene transitions, pause UI, audio synchronization or local database writes are exercised.

The Unity tests assert that the decoded v22 frames retain each player’s signed input calibration, then run ReplayAnalyzer directly on those frames at 30, 60, 120 and 144 FPS. No values are patched after loading. The HTTP check always uses the original Unity file. A passing Unity suite alone does not establish server parity.

The last note is at 3 seconds. In mixed runs both players activate Star Power at 2.99 seconds of input time. One has 25 ms input calibration, the other has zero. The calibrated player's last input is stored at 2.975 seconds. Without the per-player offset, replay analysis places it before the other player's activation. The extended cases let Star Power expire to separate timing statistics at song end from points awarded at the last note.
