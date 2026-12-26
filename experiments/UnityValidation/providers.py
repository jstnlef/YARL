"""Run the Unity provider tests against a fresh pilot and a read-only provider."""
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile
from threading import Thread
from urllib.parse import parse_qs, urlsplit
import urllib.request
import uuid
import xml.etree.ElementTree as ET

from verify import HERE, POLICY, native_server


def seed(url, recordings, password):
    credentials = json.dumps(dict(username="Player_1", password=password)).encode()
    request = urllib.request.Request(url + "/user/register", credentials, {"Content-Type": "application/json"})
    with urllib.request.urlopen(request, timeout=10) as response:
        session = json.load(response)["data"]
    player = dict(accountId=session["account"]["accountId"], token=session["token"])
    for case, roster in [("solo", [player]), ("band", [player, None])]:
        folder = recordings / case
        replay, = folder.glob("*.replay")
        response = subprocess.check_output([
            "curl", "-fsS", "--max-time", "45", "-H", f"Idempotency-Key: {uuid.uuid4()}",
            "-F", "participants=<-;type=application/json",
            "-F", f"scoringChart=@{folder / 'scoring.bin'};type=application/octet-stream",
            "-F", f"replayFile=@{replay};type=application/octet-stream", url + "/submissions"
        ], input=json.dumps(roster).encode())
        result, = json.loads(response)["data"]["results"]
        if result["outcome"] != "credited":
            raise RuntimeError(f"Pilot did not credit {case}: {result.get('reasons')}")


class Community(BaseHTTPRequestHandler):
    """One performance can earn a raw band score and a solo score on a different preset."""
    def send(self, data, status=200):
        binary = isinstance(data, bytes)
        if not binary and status == 200:
            data = dict(success=True, data=data)
        body = data if binary else json.dumps(data).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/octet-stream" if binary else "application/json")
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        url = urlsplit(self.path)
        if "Authorization" in self.headers or "Cookie" in self.headers:
            return self.send_error(403)
        if url.path == "/redirect/provider/info":
            self.send_response(302)
            self.send_header("Location", "/community/provider/info")
            self.end_headers()
        elif url.path == "/community/provider/info":
            self.send(dict(**POLICY, displayName="Example", providerType="community", apiVersion="v1",
                           enginePresets=["Default", "Tight + Keys"], capabilities=dict(
                               supportsBand=True, supportsLeaderboardRead=True, supportsReplayUpload=False,
                               supportsAccounts=False, supportsAccountRegistration=False)))
        elif url.path == "/community/files/ensemble.replay":
            self.send(self.server.replay)
        elif match := re.fullmatch(r"/community/songs/([0-9a-fA-F]{40})/status", url.path):
            known = match[1].lower() == self.server.song
            self.send(dict(songEligible=known, submissionAllowed=False, sourceFamily=None,
                           reasonCode="read_only" if known else "unknown_song"))
        elif url.path == f"/community/leaderboards/song/{self.server.song}/band":
            self.send(dict(entries=[self.row("band", self.slots(), 2860)], nextCursor=None))
        elif url.path == f"/community/leaderboards/song/{self.server.song}/solo":
            query = parse_qs(url.query)
            slot = self.slots()[1]
            entries = []
            matches = all(query.get(k) == [slot[k]] for k in ("gameMode", "instrument", "difficulty"))
            if matches and query.get("enginePreset") == ["Tight + Keys"]:
                entries.append(self.row("solo", [slot], 360, enginePreset="Tight + Keys"))
            self.send(dict(entries=entries, nextCursor=None))
        elif url.path.startswith("/community/leaderboards/song/"):
            self.send(dict(status=404, code="board_not_found", retryable=False), 404)
        else:
            self.send_error(404)

    def row(self, key, slots, score, **extra):
        return dict(entryId=key, songHash=self.server.song, slots=slots, score=score, rank=1,
                    replayUrl="files/ensemble.replay", **extra)

    @staticmethod
    def slots():
        return [
            dict(gameMode="ProKeys", instrument="Keys", difficulty="Expert", account=None),
            dict(gameMode="ProKeys", instrument="ProKeys", difficulty="Expert",
                 account=dict(accountId="1", displayName="Pianist")),
            dict(gameMode="Vocals", instrument="PartyVocals", difficulty="Expert",
                 vocalSelection="Harmonies", account=None)
        ]


def import_chart(executable, recordings, temp, folder, title):
    profile = json.loads((HERE / "profile.json").read_text())
    songs = profile["metadata"]["songs"]
    profile["metadata"]["songs"] = [song for song in songs if song["title"] == title]
    source = temp / (folder + ".json")
    source.write_text(json.dumps(profile))
    release = temp / folder
    subprocess.run([executable, "catalog", "import", source, "yarg",
                    recordings / "charts" / folder, release], check=True)
    return release


def main(executable, recordings, unity, project):
    with tempfile.TemporaryDirectory() as temp, HTTPServer(("127.0.0.1", 0), Community) as community:
        temp = Path(temp)
        # Each provider sees just one chart. Get both hashes from Core without editing a manifest.
        release = import_chart(executable, recordings, temp, "song", "Test")
        extended = import_chart(executable, recordings, temp, "extended", "Extended")
        song, = json.loads((extended / "catalog.json").read_text())["songs"]
        community.song = song["songHash"]
        replay, = (recordings / "ensemble-expert").glob("*.replay")
        community.replay = replay.read_bytes()

        flags = ("LeaderboardRead", "Accounts", "AccountRegistration", "ReplayUpload")
        options = {"Leaderboards__Provider__Capabilities__Supports" + flag: "true" for flag in flags}
        with native_server(executable, temp, release, Leaderboards__StandingsDatabase=str(temp / "scores.sqlite"),
                           **options) as pilot:
            password = secrets.token_hex(16)
            seed(pilot, recordings, password)
            env = dict(os.environ, YARL_UNITY_OUTPUT=str(recordings), YARL_PILOT=pilot,
                       YARL_COMMUNITY=f"http://127.0.0.1:{community.server_port}/community/",
                       YARL_TEST_PASSWORD=password)
            results = recordings / "providers.xml"
            if results.exists():
                results.unlink()
            Thread(target=community.serve_forever, daemon=True).start()
            try:
                subprocess.run([unity, "-batchmode", "-nographics", "-projectPath", project, "-runTests",
                                "-testPlatform", "EditMode", "-assemblyNames", "YARG.EditModeTests",
                                "-testFilter", "UnityProviderTests", "-testResults", results,
                                "-logFile", recordings / "providers.log", "-offline",
                                "-persistent-data-path", temp / "game"], env=env, check=True, timeout=300)
                tests = ET.parse(results).findall(".//test-case")
                if len(tests) != 3 or any(test.get("result") != "Passed" for test in tests):
                    raise RuntimeError("Expected the Unity provider tests to run and pass")
                print(f"Unity provider tests passed: {len(tests)}")
            finally:
                community.shutdown()


if __name__ == "__main__":
    main(*(Path(arg).resolve() for arg in sys.argv[1:]))
