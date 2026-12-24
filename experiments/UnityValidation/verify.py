"""Compare YARG's Unity gameplay scores with an isolated native YARL server."""
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import urllib.request

HERE = Path(__file__).resolve().parent
CASES = ["solo", "band", "paused", "excessive-pauses", "calibrated-expired",
         "calibrated", "mixed-calibration", "mixed-expired", "instruments"]


def verify(url, folder):
    replay, = folder.glob("*.replay")
    live = [list(map(int, row.split(","))) for row in (folder / "live.csv").read_text().splitlines()]
    response = subprocess.check_output([
        "curl", "-fsS", "--max-time", "30", "-F", "reqType=replayOnly",
        "-F", f"replayFile=@{replay}", url + "/replay/register"
    ])
    result = json.loads(response)["data"]
    players = [[p["calculatedScore"], p["calculatedBandBonus"]] for p in result["players"]]
    denied = folder.name == "excessive-pauses"
    expected = "ineligible" if denied else "eligible"
    print(folder.name, "Unity", sum(map(sum, live)), "YARL", result["calculatedBandScore"],
          "bonus", result["bandBonusScore"], result["replayEligibility"], flush=True)
    if not (result["replayVersion"] == 22 and result["engineVersion"] == result["validatorEngineVersion"]
            and result["scoreVerified"] and players == live
            and result["calculatedBandScore"] == sum(map(sum, live))
            and result["replayEligibility"] == expected
            and result["eligibility"] == ("ineligible" if denied else "indeterminate")
            and ("excessive_pauses" in result["reasons"]) == denied
            and (result["normalizedBandPercent"] is not None) == (len(live) > 1 and not denied)):
        print("  mismatch", live, players, result["reasons"], flush=True)
        return False
    return True


def main(executable, recordings):
    with tempfile.TemporaryDirectory() as temp:
        release = Path(temp) / "release"
        subprocess.run([executable, "catalog", "import", HERE / "profile.json", "yarg",
                        HERE / "song", release], check=True)
        env = dict(os.environ, ASPNETCORE_ENVIRONMENT="Development",
                   Leaderboards__EnableReplayVerification="true",
                   Leaderboards__OfficialSongCatalog__ReleaseDirectories__0=str(release))
        log = Path(temp) / "server.log"
        with log.open("w") as output:
            server = subprocess.Popen([executable, "--urls", "http://127.0.0.1:0"], env=env,
                                      cwd=temp, stdout=output, stderr=subprocess.STDOUT)
            try:
                for _ in range(100):
                    match = re.search(r"Now listening on: (http://127\.0\.0\.1:\d+)", log.read_text())
                    if match or server.poll() is not None:
                        break
                    time.sleep(.1)
                if not match:
                    raise RuntimeError(log.read_text())
                url = match.group(1)
                song = json.loads((release / "catalog.json").read_text())["songs"][0]
                with urllib.request.urlopen(f"{url}/songs/{song['songHash']}/status", timeout=10) as status:
                    if json.load(status)["data"]["releaseTag"] != "unity-test-1":
                        raise RuntimeError("Wrong catalog release")
                failures = [case for case in CASES if not verify(url, recordings / case)]
                if failures:
                    raise SystemExit("Validation failed: " + ", ".join(failures))
            finally:
                server.terminate()
                server.wait(timeout=10)


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
