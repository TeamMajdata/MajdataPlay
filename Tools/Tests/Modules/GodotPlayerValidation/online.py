"""Exercise the real Godot login scene against isolated MajdataNet test responses."""

import argparse
import base64
import hashlib
import json
import os
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import subprocess
import sys
import threading
import time
from urllib.parse import urlsplit


CHART_ID = "00112233-4444-5555-6666-777788889999"
PLAYER = {"username": "player", "nickname": "Player"}


def mounted_chart(project):
    """Read catalog metadata directly from the shipped MAJTITLE file."""
    path = project.parent / "Assets/StreamingAssets/MaiCharts/Original/MAJTITLE/maidata.txt"
    data = path.read_bytes()
    tags = dict(line[1:].split("=", 1) for line in data.decode("utf-8-sig").splitlines()
                if line.startswith("&") and "=" in line)
    # Simai uses this file identity in favorites and in the original chart catalog.
    digest = base64.b64encode(hashlib.md5(data, usedforsecurity=False).digest()).decode()
    return {"id": CHART_ID, "title": tags["title"], "artist": tags["artist"],
            "levels": [tags.get(f"lv_{level}") for level in range(1, 8)],
            "designer": tags.get("des", ""), "hash": digest}


class Endpoint(BaseHTTPRequestHandler):
    """Serve the response shapes from OnlineTests without a public account."""

    def log_message(self, *_):
        # Never print query strings or form fields.
        pass

    def respond(self):
        path = urlsplit(self.path).path
        content = self.rfile.read(int(self.headers.get("Content-Length", "0")))
        self.server.routes.append((self.command, path))
        self.server.user_agents.add(self.headers.get("User-Agent", ""))
        print("[Loopback]", self.command, path, flush=True)
        status, body = 200, {}
        if path in self.server.media:
            payload = self.server.media[path].read_bytes()
            self.server.downloads.append(self.path)
            # Leave the player a few frames before the first byte to display its progress.
            time.sleep(0.25)
            self.send_response(200)
            self.send_header("Content-Type", "application/octet-stream")
            self.send_header("Content-Length", str(len(payload)))
            self.end_headers()
            self.wfile.write(payload)
            return
        if path == "/api/machine/auth/request":
            status, body = 201, {"requestId": "request"}
        elif path == "/api/machine/auth/check":
            status = 202
        elif path == "/api/account/profile":
            self.server.profile_times.append(time.monotonic() - self.server.started)
            body = PLAYER
        elif path == "/api/recommend/feed" and self.server.recommend:
            body = [self.server.chart]
        elif path == "/api/recommend/impressions" and self.command == "POST":
            self.server.impressions.append(json.loads(content))
            status = 204
        elif path == "/api/maichart/info":
            body = [{"metadata": self.server.chart}]
        elif path == "/api/maichart/list":
            body = [self.server.chart]
        elif path == f"/api/maiscore/leaderboard/chart/by-id/{CHART_ID}":
            scores = [{"player": PLAYER, "acc": 98.125},
                      {"player": {"username": "rival"}, "acc": 99.5}]
            body = {"scores": [scores] * 7, "hash": self.server.chart["hash"]}
        elif path == f"/api/maichart/{CHART_ID}/interactsum":
            body = {"chartId": CHART_ID, "plays": 3, "score": 4, "comments": 1, "myVote": 1}
        elif path.startswith("/api/maiscore/level/") and self.command == "POST":
            self.server.scores.append(json.loads(content))
        elif path == f"/api/maichart/{CHART_ID}/vote" and self.command == "PUT":
            self.server.votes.append(json.loads(content))
            body = {"score": 3, "upvotes": 4, "downvotes": 1, "myVote": 0}
        elif path == f"/api/maichart/{CHART_ID}/comments" and self.command == "POST":
            self.server.comments.append(json.loads(content))
            # Leave time to observe the disabled controls of the result screen.
            time.sleep(1)
            status = 201
            body = {"id": "65f0c0ffee0000000000000b", "author": "player", "body": "test"}
        elif path == f"/api/maichart/{CHART_ID}/comments":
            body = {"items": [{"id": "65f0c0ffee0000000000000a", "author": "player",
                               "body": self.server.chart["title"]}], "total": 1}
        elif path == "/api/account/gamesetting" and self.command == "POST":
            body = {"username": "player", "userSettingJson": base64.b64encode(content).decode()}
        elif path == "/api/maichart/changes":
            status = 404
        elif path in ("/api/account/scores", "/api/recommend/song",
                      "/api/recommend/feed", "/api/account/favorite/collection/list"):
            body = []
        elif path not in ("/api/machine/register", "/api/machine/auth/revoke",
                          "/api/account/Login", "/api/account/logout", "/api/info",
                          "/api/account/gamesetting", "/api/machine/unregister"):
            status = 404
        response = b"" if status == 204 else json.dumps(body).encode()
        self.send_response(status)
        if path == "/api/machine/auth/request":
            self.send_header("Location", "https://portal.invalid/approve")
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(response)))
        self.end_headers()
        self.wfile.write(response)

    do_GET = do_POST = do_PUT = respond


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--recommend", action="store_true", help="Visit a recommendation twice and verify one impression")
    mode.add_argument("--heartbeat", action="store_true", help="Observe an original five-minute account heartbeat")
    mode.add_argument("--round", action="store_true", help="Play MAJTITLE and test local result submission")
    mode.add_argument("--media", action="store_true", help="Use verify.py's empty mobile pack and a loopback chart")
    args = parser.parse_args()
    folder = Path(__file__).resolve().parent
    project = folder.parents[3] / "Godot"
    with ThreadingHTTPServer(("127.0.0.1", 0), Endpoint) as server:
        server.routes = []
        server.started = time.monotonic()
        server.profile_times = []
        server.user_agents = set()
        server.recommend = args.recommend
        server.impressions = []
        server.scores, server.votes, server.comments = [], [], []
        server.chart = mounted_chart(project)
        server.media = {}
        server.downloads = []
        base = f"/api/maichart/{CHART_ID}/"
        if args.media:
            if not os.environ.get("MAJDATA_TEST_PROFILE"):
                raise SystemExit("Run verify.py --case online-media with a temporary library")
            original = project.parent / "Assets/StreamingAssets/MaiCharts/Original/MAJTITLE"
            server.media = {base + kind: original / name for kind, name in
                            (("chart", "maidata.txt"), ("track", "track.opus"), ("image", "bg.jpg"))}
        worker = threading.Thread(target=server.serve_forever, daemon=True)
        worker.start()
        try:
            command = [os.environ.get("GODOT", "godot"), "--headless", "--max-fps", "120",
                       "--path", str(project), "--script", str(folder / "run.gd"),
                       "--", "--online", str(server.server_port)]
            timeout = 50
            if args.round or args.media:
                command.append("--online-round")
                if args.media:
                    command.append("--online-media")
                timeout = 200
            elif args.recommend:
                command.append("--recommend")
            elif args.heartbeat:
                command.append("--heartbeat")
                timeout = 360
            result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                    text=True, timeout=timeout)
            print(result.stdout, end="")
            if result.returncode or "ONLINE_VALIDATION_PASSED" not in result.stdout:
                raise SystemExit("Login scene validation failed")
            if "ERROR:" in result.stdout:
                raise SystemExit("Godot raised a runtime error")
        finally:
            server.shutdown()
            worker.join()
        platform = {"darwin": "macOS", "win32": "Windows", "linux": "Linux"}[sys.platform]
        if len(server.user_agents) != 1 or not next(iter(server.user_agents)).startswith(f"MajdataPlay {platform}/"):
            raise SystemExit(f"Expected one source {platform} user agent on every API and media request")
        print("GODOT_PLATFORM_AGENT_PASSED", platform)
        if args.recommend:
            if len(server.impressions) != 1:
                raise SystemExit("Expected one report for the two visits to the same recommendation")
            report = json.dumps(server.impressions[0])
            if server.chart["hash"] not in report or "play-feed" not in report:
                raise SystemExit("The reported impression did not match the selected chart and feed")
            print("GODOT_RECOMMEND_VALIDATION_PASSED")
        if args.heartbeat:
            if not any(seconds >= 295 for seconds in server.profile_times):
                raise SystemExit("The authenticated profile was not refreshed after the heartbeat interval")
            print("GODOT_HEARTBEAT_VALIDATION_PASSED")
        if args.round or args.media:
            if "GODOT_PLAYER_VALIDATION_PASSED" not in result.stdout:
                raise SystemExit("Online chart did not complete")
            if len(server.scores) != 1 or not 0 < server.scores[0]["dxScore"] < 117:
                raise SystemExit("Score upload count or payload mismatch")
            if len(server.votes) != 1 or server.votes[0].get("value") != 0:
                raise SystemExit("The revised vote wasn't sent once")
            if len(server.comments) != 1 or server.comments[0].get("body") != "test":
                raise SystemExit("The edited comment wasn't sent once")
        required = [("POST", "/api/machine/register"), ("POST", "/api/machine/auth/request"),
                    ("POST", "/api/account/Login"), ("GET", "/api/account/profile"),
                    ("POST", "/api/machine/auth/revoke"), ("GET", "/api/account/scores"),
                    ("GET", "/api/account/gamesetting"), ("POST", "/api/account/logout"),
                    ("POST", "/api/machine/auth/request"), ("POST", "/api/machine/auth/revoke")]
        cursor = iter(server.routes)
        for route in required:
            if route not in cursor:
                raise SystemExit(f"Missing or out-of-order request {route}")
        if args.media:
            expected = {"chart": 1, "image": 1, "image?fullImage=true": 1, "track": 2}
            for resource, count in expected.items():
                if server.downloads.count(base + resource) != count:
                    raise SystemExit(f"Expected {count} {resource} request(s), saw {server.downloads}")
            if ("GET", base + "video") not in server.routes:
                raise SystemExit("The original optional background movie was not requested")
            print("GODOT_ONLINE_MEDIA_VALIDATION_PASSED")
        elif any(path.endswith(("/track", "/video", "/chart", "/image")) for _, path in server.routes):
            raise SystemExit("A mounted item requested an external chart resource")
        if ("GET", "/api/maichart/list") not in server.routes:
            raise SystemExit("Online catalog wasn't requested")
    print("LOOPBACK_VALIDATION_PASSED")


if __name__ == "__main__":
    main()
