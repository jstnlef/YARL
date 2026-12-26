"""Compare YARG's Unity gameplay scores with an isolated native YARL server."""
import hashlib
import json
import math
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request

HERE = Path(__file__).resolve().parent
POLICY = {"ruleset": "official-default-v1", "replayVersion": 22, "engineVersion": 10}
CASES = ["solo", "band", "paused", "excessive-pauses", "calibrated-expired",
         "calibrated", "mixed-calibration", "mixed-expired", "instruments",
         "keys", "keys-miss", "pro-keys", "vocals", "harmonies", "harm2", "ensemble", "ensemble-expert"]


def verify(url, folder, manifest_sha256, song_hashes):
    replay, = folder.glob("*.replay")
    live = [list(map(int, row.split(","))) for row in (folder / "live.csv").read_text().splitlines()]
    response = subprocess.check_output([
        "curl", "-fsS", "--max-time", "30",
        "-F", f"scoringChart=@{folder / 'scoring.bin'};type=application/octet-stream",
        "-F", f"replayFile=@{replay}", url + "/submissions"
    ])
    result = json.loads(response)["data"]
    if result.get("catalogManifestSha256") != manifest_sha256 or result["songHash"] not in song_hashes:
        print(folder.name, "wrong catalog revision or song", flush=True)
        return False
    players = [[p["calculatedScore"], p["calculatedBandBonus"]] for p in result["players"]]
    denied = folder.name == "excessive-pauses"
    expected = "ineligible" if denied else "eligible"
    reference = result["expertReferenceScore"]
    percent = result["normalizedBandPercent"]
    total = sum(map(sum, live))
    if len(live) > 1 and not denied:
        expected_reference = {"instruments": 750, "ensemble": 2860, "ensemble-expert": 2860}.get(folder.name, 700)
        normalized = (reference == expected_reference and percent is not None
                      and math.isclose(percent, 100 * total / expected_reference))
    else:
        normalized = reference is None and percent is None
    print(folder.name, "Unity", sum(map(sum, live)), "YARL", result["calculatedBandScore"],
          "bonus", result["bandBonusScore"], "reference", reference, result["replayEligibility"], flush=True)
    if not (POLICY.items() <= result.items() and result["engineVersion"] == result["validatorEngineVersion"]
            and result.get("validatorBuild") and result.get("coreBuild")
            and result["scoreVerified"] and players == live
            and result["calculatedBandScore"] == total
            and result["bandBonusScore"] == sum(row[1] for row in live)
            and result["replayHeaderScore"] == sum(row[0] for row in live)
            and result["replayEligibility"] == expected
            and result["eligibility"] == ("ineligible" if denied else "indeterminate")
            and ("excessive_pauses" in result["reasons"]) == denied
            and normalized):
        print("  mismatch", live, players, result["reasons"], flush=True)
        return False
    return True


def main(executable, recordings):
    with tempfile.TemporaryDirectory() as temp:
        release = Path(temp) / "release"
        subprocess.run([executable, "catalog", "import", HERE / "profile.json", "yarg",
                        recordings / "charts", release], check=True)
        if list(release.iterdir()) != [release / "catalog.json"]:
            raise RuntimeError("Expected a manifest-only release")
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
                with urllib.request.urlopen(f"{url}/provider/info", timeout=10) as response:
                    provider = json.load(response)["data"]
                    if provider["apiVersion"] != "v1" or not POLICY.items() <= provider.items():
                        raise RuntimeError(f"Unexpected provider version policy: {provider}")
                    capabilities = provider["capabilities"]
                    if capabilities != {
                        "supportsBand": True,
                        "supportsLeaderboardRead": False,
                        "supportsAccounts": False,
                        "supportsReplayUpload": False,
                        "supportsAccountRegistration": False,
                    }:
                        raise RuntimeError(f"Unexpected public capabilities: {capabilities}")
                try:
                    urllib.request.urlopen(f"{url}/songs/bad-hash/status", timeout=10)
                except urllib.error.HTTPError as error:
                    problem = json.load(error)
                    if (error.code != 400 or problem["status"] != 400 or problem["retryable"]
                            or problem["code"] != "invalid_song_hash"):
                        raise RuntimeError(f"Unexpected provider problem: {problem}") from error
                else:
                    raise RuntimeError("Provider accepted an invalid song hash")
                with urllib.request.urlopen(f"{url}/songs/{'0' * 40}/status", timeout=10) as response:
                    unknown = json.load(response)["data"]
                    if (unknown["songEligible"] or unknown["submissionAllowed"]
                            or unknown["reasonCode"] != "not_in_official_catalog"):
                        raise RuntimeError(f"Unexpected unknown song status: {unknown}")
                manifest = (release / "catalog.json").read_bytes()
                manifest_sha256 = hashlib.sha256(manifest).hexdigest()
                song_hashes = {song["songHash"] for song in json.loads(manifest)["songs"]}
                if len(song_hashes) != 2:
                    raise RuntimeError("Expected both Unity test charts")
                for song_hash in song_hashes:
                    with urllib.request.urlopen(f"{url}/songs/{song_hash}/status", timeout=10) as status:
                        data = json.load(status)["data"]
                        if data["releaseTag"] != "unity-test-2":
                            raise RuntimeError("Wrong catalog release")
                        if not (data["songEligible"] and not data["submissionAllowed"]
                                and data["reasonCode"] == "replay_upload_disabled"):
                            raise RuntimeError(f"Unexpected ranked submission status: {data}")
                failures = [case for case in CASES if not verify(url, recordings / case, manifest_sha256, song_hashes)]
                if failures:
                    raise SystemExit("Validation failed: " + ", ".join(failures))
            finally:
                server.terminate()
                server.wait(timeout=10)


if __name__ == "__main__":
    main(Path(sys.argv[1]).resolve(), Path(sys.argv[2]).resolve())
