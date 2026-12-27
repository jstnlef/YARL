"""Run Unity against a fresh pilot and a second provider with different credit rules."""
from email import policy
from email.parser import BytesParser
from http.server import BaseHTTPRequestHandler, HTTPServer
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
from threading import Thread
from urllib.parse import parse_qs, urlsplit
import xml.etree.ElementTree as ET

from verify import HERE, POLICY, native_server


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

    account = dict(accountId="club-id", displayName="Club player")
    token = "club-session"

    def do_POST(self):
        if "Authorization" in self.headers or "Cookie" in self.headers:
            return self.send_error(403)
        length = int(self.headers["Content-Length"])
        if self.path == "/community/user/login":
            if json.loads(self.rfile.read(length))["username"] != "ClubPlayer":
                return self.send_error(403)
            return self.send(dict(account=self.account, token=self.token, expiresAt="2099-01-01T00:00:00Z"))
        if self.path != "/community/submissions":
            return self.send_error(404)

        key = self.headers.get("Idempotency-Key")
        if not key:
            return self.send_error(400)
        self.server.attempts.append(key)
        if len(self.server.attempts) == 1:
            # Lose the connection before accepting a complete upload.
            self.rfile.read(length // 2)
            self.close_connection = True
            return
        if key != self.server.attempts[0]:
            return self.send(dict(status=409, code="idempotency_conflict", retryable=False), 409)

        body = self.rfile.read(length)
        header = f"Content-Type: {self.headers['Content-Type']}\r\n\r\n".encode()
        form = BytesParser(policy=policy.default).parsebytes(header + body)
        fields = {p.get_param("name", header="content-disposition"): p.get_payload(decode=True)
                  for p in form.iter_parts()}
        replay, = self.server.flow.glob("*.replay")
        if (json.loads(fields["participants"]) != [dict(accountId="club-id", token=self.token), None]
                or fields["replayFile"] != replay.read_bytes()
                or fields["scoringChart"] != (self.server.flow / "scoring.bin").read_bytes()):
            return self.send_error(400)
        if not self.server.credited:
            self.server.credited = True
            # Record credit, then disconnect partway through the response.
            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", "100")
            self.end_headers()
            self.wfile.write(b'{"success":')
            self.close_connection = True
            return

        band, solo = self.guitar_entries()
        self.send(dict(submissionId=key, songHash=self.server.guitar, results=[
            dict(slot=None, outcome="credited", personalBest=True, standing=band),
            dict(slot=0, outcome="credited", personalBest=True, standing=solo),
            dict(slot=1, outcome="rejected", reasons=["guest"])]))

    def guitar_entries(self):
        slot = dict(gameMode="FiveFretGuitar", instrument="FiveFretGuitar", difficulty="Expert", account=self.account)
        band = dict(entryId="group", songHash=self.server.guitar, slots=[slot, {**slot, "account": None}],
                    rank=1, score=600)
        solo = dict(entryId="individual", songHash=self.server.guitar, slots=[slot], rank=1, score=200,
                    enginePreset="Default")
        return band, solo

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
                               supportsBand=True, supportsLeaderboardRead=True, supportsReplayUpload=True,
                               supportsAccounts=True, supportsAccountRegistration=False)))
        elif url.path == "/community/files/ensemble.replay":
            self.send(self.server.replay)
        elif match := re.fullmatch(r"/community/songs/([0-9a-fA-F]{40})/status", url.path):
            if match[1].lower() == self.server.guitar:
                return self.send(dict(songEligible=True, submissionAllowed=True, sourceFamily=None, reasonCode=None))
            known = match[1].lower() == self.server.song
            self.send(dict(songEligible=known, submissionAllowed=False, sourceFamily=None,
                           reasonCode="read_only" if known else "unknown_song"))
        elif url.path.startswith(f"/community/leaderboards/song/{self.server.guitar}/"):
            band, solo = self.guitar_entries()
            entry = band if url.path.endswith("/band") else solo
            self.send(dict(entries=[entry] if self.server.credited else [], nextCursor=None))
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
        # Both providers accept the guitar chart. Only the community provider lists the extended one.
        release = import_chart(executable, recordings, temp, "song", "Test")
        extended = import_chart(executable, recordings, temp, "extended", "Extended")
        song, = json.loads((extended / "catalog.json").read_text())["songs"]
        community.song = song["songHash"]
        community.guitar = json.loads((release / "catalog.json").read_text())["songs"][0]["songHash"]
        community.flow = temp / "performance"
        community.attempts = []
        community.credited = False
        replay, = (recordings / "ensemble-expert").glob("*.replay")
        community.replay = replay.read_bytes()

        flags = ("LeaderboardRead", "Accounts", "AccountRegistration", "ReplayUpload")
        options = {"Leaderboards__Provider__Capabilities__Supports" + flag: "true" for flag in flags}
        with native_server(executable, temp, release, Leaderboards__StandingsDatabase=str(temp / "scores.sqlite"),
                           **options) as pilot:
            env = dict(os.environ, YARL_UNITY_OUTPUT=str(recordings), YARL_PILOT=pilot,
                       YARL_FLOW=str(community.flow), YARL_COMMUNITY=f"http://127.0.0.1:{community.server_port}/community/")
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
                if len(community.attempts) != 3 or len(set(community.attempts)) != 1:
                    raise RuntimeError("Expected one stable submission key through both connection failures")
                if len(tests) != 5 or any(test.get("result") != "Passed" for test in tests):
                    raise RuntimeError("Expected the Unity provider tests to run and pass")
                print(f"Unity provider tests passed: {len(tests)}")
            finally:
                community.shutdown()


if __name__ == "__main__":
    main(*(Path(arg).resolve() for arg in sys.argv[1:]))
