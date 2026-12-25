"""Play the existing MAJTITLE Easy chart on a foreground, isolated Android debug emulator."""

import argparse
import datetime
import math
import re
import sqlite3
import statistics
import subprocess
import time


PACKAGE = "net.majdata.majdataplay"
BEAT = 60 / 130
TRACE = re.compile(r"\[([0-9 :.-]+)\]\[D\]\[Audio\]\[SyncTrace\] t=(\S+) mono=\S+ game=(\S+) raw=(\S+) heard=(\S+) rendered=\S+ answer=(\S+)")
SCORE = re.compile(r"\[Result\] MAJTITLE Easy CP=(\d+) P=(\d+) Great=(\d+) Good=(\d+) Miss=(\d+) DX=(\d+)/117 Accuracy=([\d.]+)%")


class Emulator:
    """Send ordinary Android input events only to the selected local emulator."""

    def __init__(self, serial):
        self.adb = ["adb", "-s", serial]
        if not re.fullmatch("emulator-[0-9]+", serial) or self.command("shell", "getprop", "ro.kernel.qemu") != "1":
            raise RuntimeError("This replay requires an isolated local Android emulator")
        self.pid = self.command("shell", "pidof", PACKAGE)
        if not self.pid.isdecimal():
            raise RuntimeError("Launch a single MajdataPlay debug instance first")
        self.ensure_foreground()
        if self.command("shell", "wm", "size").splitlines()[-1].split()[-1] != "540x960":
            raise RuntimeError("Use the validation emulator's 540x960 portrait resolution")
        self.logs = self.read()
        selection = [line for line in self.logs.splitlines() if "[List]" in line]
        if not selection or "[List] MAJTITLE Easy 3" not in selection[-1]:
            raise RuntimeError("Select MAJTITLE Easy 3 before starting")
        self.first_line = ""
        self.game_time = 0.0

    def command(self, *args):
        return subprocess.check_output(self.adb + list(args), timeout=12, text=True, errors="replace").strip()

    def ensure_foreground(self):
        top = self.command("shell", "dumpsys", "activity", "activities")
        if not any("topResumedActivity" in line and PACKAGE + "/" in line for line in top.splitlines()):
            raise RuntimeError("MajdataPlay lost focus during replay")
        if self.command("shell", "pidof", PACKAGE) != self.pid:
            raise RuntimeError("The debug player restarted")

    def resume(self):
        """Exercise the activity lifecycle while the delayed preview is still opening."""
        self.ensure_foreground()
        self.command("shell", "input", "keyevent", "KEYCODE_HOME")
        time.sleep(1.25)
        result = self.command("shell", "am", "start", "-W", "-n", PACKAGE + "/com.godot.game.GodotAppLauncher")
        if "Status: ok" not in result:
            raise RuntimeError("The player did not resume after an Android launcher intent")
        self.ensure_foreground()
        time.sleep(0.75)
        if "Application resumed" not in self.read():
            raise RuntimeError("The native player did not resume its audio session")
        print("GODOT_ANDROID_RESUME_PASSED", flush=True)

    def check_scaling(self):
        """Check the 80 percent system surface and the separate 75 percent Godot scene."""
        log = self.read()
        reports = [line for line in log.splitlines() if "Display buffer " in line]
        if not reports or "Display buffer 432x768, scene 324x576, system scaling Active" not in reports[-1]:
            raise RuntimeError("The scaled render target was not confirmed")
        output = self.command("shell", "dumpsys", "SurfaceFlinger")
        surface = [line for line in output.splitlines() if PACKAGE in line and "SurfaceView" in line]
        if not any("w/h:432x768" in line for line in surface):
            raise RuntimeError("Android is not presenting the requested 432x768 surface")
        print("GODOT_ANDROID_SCALING_PASSED", flush=True)

    def read(self):
        return self.command("logcat", "-d", "--pid=" + self.pid, "-v", "epoch", "-s", "godot", "DOTNET")

    def current(self):
        log = self.read()
        if self.first_line not in log:
            raise RuntimeError("The emulator log rotated during replay")
        return log[log.index(self.first_line):]

    def check_keyboard(self, enabled):
        """Verify the configured external ring against Android key events at an unchanged selection."""
        for code, level in (("KEYCODE_W", "Basic"), ("KEYCODE_Q", "Easy")):
            self.ensure_foreground()
            previous = self.read().count("[List]")
            self.command("shell", "input", "keyboard", "keyevent", "--duration", "120", code)
            limit = time.monotonic() + (4 if enabled else 1)
            while time.monotonic() < limit:
                messages = [line for line in self.read().splitlines() if "[List]" in line][previous:]
                if messages:
                    if not enabled:
                        raise RuntimeError("An inactive keyboard changed the selected difficulty")
                    if f"[List] MAJTITLE {level} " not in messages[-1]:
                        raise RuntimeError(f"Expected MAJTITLE {level} after {code}")
                    break
                time.sleep(0.1)
            else:
                if enabled:
                    raise RuntimeError(f"The selected keyboard did not respond to {code}")
            time.sleep(0.35)
        self.ensure_foreground()
        print("GODOT_ANDROID_KEYBOARD_PASSED", "enabled" if enabled else "disabled", flush=True)

    def until(self, beat, adjustment=0):
        # Anchor each gesture in the source AudioSyncTrace instead of the host's APK startup time.
        target = 0.060 + beat * BEAT + adjustment
        time.sleep(max(0, self.game_time + target - time.monotonic() - 0.75))
        self.ensure_foreground()
        offsets = []
        for _ in range(5):
            start = time.monotonic()
            raw, zone = self.command("shell", "date", "+%s.%N/%z").split("/")
            stop = time.monotonic()
            offsets.append((stop - start, (start + stop) / 2 - float(raw)))
        matches = TRACE.findall(self.current())
        if not matches:
            raise RuntimeError("Enable Debug.DebugLevel=Debug and the BassSimple backend")
        timestamp, _, game, *_ = matches[-1]
        device = datetime.datetime.strptime(timestamp + zone, "%Y-%m-%d %H:%M:%S.%f%z")
        self.game_time = device.timestamp() + min(offsets)[1] - float(game)
        # Allow for the adb command and the next input sample.
        time.sleep(max(0, self.game_time + target - time.monotonic() - 0.031))

    def gesture(self, lane, radius, duration=86, slide=False):
        angle = (lane - 0.5) * math.pi / 4
        x = round(radius * math.sin(angle))
        y = round(-radius * math.cos(angle))
        start = (270 + x, 690 + y)
        end = (270 - x, 690 - y) if slide else start
        self.command("shell", "input", "touchscreen", "swipe", *map(str, (*start, *end, duration)))

    def count(self):
        # The test profile contains only local, disposable scores. Do not print any identifiers.
        data = subprocess.check_output(self.adb + ["exec-out", "run-as", PACKAGE, "cat", "files/MajScores.db"],
                                       timeout=12)
        db = sqlite3.connect(":memory:")
        try:
            db.deserialize(data)
            if db.execute("PRAGMA integrity_check").fetchone() != ("ok",):
                raise RuntimeError("The emulator score database failed its integrity check")
            return db.execute("SELECT COALESCE(SUM(PlayCount), 0) FROM LevelScores WHERE TotalDXScore = 117").fetchone()[0]
        finally:
            db.close()

    def play(self):
        before = self.count()
        marker = "[Game] 39 notes"
        old = [line for line in self.logs.splitlines() if marker in line]
        self.gesture(4, 249, 105)
        limit = time.monotonic() + 30
        while time.monotonic() < limit:
            matches = [line for line in self.read().splitlines() if marker in line]
            if matches and matches[-1] not in old:
                self.first_line = matches[-1]
                self.game_time = time.monotonic() + 1.5
                break
            time.sleep(0.05)
        if "PreRollAudioSample, answer=True" not in self.first_line:
            raise RuntimeError("The selected play did not start with native pre-roll and an answer track")

        # Match run.gd's known mix of omissions, taps, a slide, touches, two holds and a break.
        for i, lane in enumerate((3, 2, 1, 5, 6, 7, 8), start=2):
            self.until(i * 8, 0.07 if i == 2 else 0)
            self.gesture(lane, 208)
        self.until(68)
        self.gesture(1, 208)
        self.until(69)
        self.gesture(1, 240, round(2000 * BEAT), slide=True)
        for i, lane in enumerate((2, 6, 1, 8, 2, 6, 1, 8)):
            self.until(72 + 4 * i)
            self.gesture(lane, 110)
        for beat, lane in ((104, 6), (112, 3)):
            self.until(beat)
            self.gesture(lane, 208, round(6000 * BEAT))
        self.until(120)
        self.gesture(7, 208)
        time.sleep(max(0, self.game_time + 87 - time.monotonic()))
        limit = time.monotonic() + 28
        while time.monotonic() < limit:
            log = self.current()
            match = SCORE.search(log)
            if match:
                break
            time.sleep(0.25)
        else:
            raise RuntimeError("The player did not reach Result")
        print(match[0], flush=True)
        cp, perfect, great, good, miss, dx = map(int, match.groups()[:6])
        if cp + perfect + great + good + miss != 39 or dx != cp * 3 + perfect * 2 + great:
            raise RuntimeError("Inconsistent result counts")
        if miss != 19 or not 0 < float(match[7]) < 100:
            raise RuntimeError("Unexpected hit distribution in the mixed replay")
        samples = [list(map(float, fields[1:])) for fields in TRACE.findall(log)]
        samples = [row for row in samples if row[0] >= 2 and all(map(math.isfinite, row))]
        if not samples or samples[-1][0] < 60:
            raise RuntimeError("Missing Android audio clock samples")
        errors = [abs(row[1] - row[3]) * 1000 for row in samples]
        self.max_clock_error = max(errors)
        print("Clock samples", len(samples), "median / maximum absolute error (ms)",
              round(statistics.median(errors), 3), round(self.max_clock_error, 3), flush=True)
        worst = samples[errors.index(self.max_clock_error)]
        print("Largest error at", round(worst[0], 3), "s, game", worst[1], "heard", worst[3], flush=True)
        if "ERROR:" in log or "][E][" in log or "[Game] Audio finished" not in log:
            raise RuntimeError("The playback log contains an error or the track did not finish")
        # ResultScreenManager also observes a second three-second delay when recording is enabled.
        recording = "[BassAudioRecorder]Native Android mixer tap" in self.logs
        time.sleep(7 if recording else 4)
        self.ensure_foreground()
        self.gesture(4, 249, 120)
        limit = time.monotonic() + 10
        while time.monotonic() < limit:
            if "[Scene] List" in self.current() and self.count() == before + 1:
                print("GODOT_ANDROID_REPLAY_PASSED")
                return
            time.sleep(0.2)
        raise RuntimeError("Missing List return or saved play count")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--serial", required=True, help="Isolated emulator serial, e.g. emulator-5554")
    parser.add_argument("--resume", action="store_true", help="Background the test player and resume before replay")
    parser.add_argument("--scaled", action="store_true", help="Verify system scaling at 80 percent and render scale at 75 percent")
    parser.add_argument("--keyboard", choices=["enabled", "disabled"],
                        help="Check W and Q against the current external button ring setting")
    parser.add_argument("--input-only", action="store_true", help="Only verify the external keyboard setting")
    parser.add_argument("--max-clock-error-ms", type=float,
                        help="Also fail if the audio clock exceeds this measured error after startup")
    args = parser.parse_args()
    if args.input_only and (not args.keyboard or args.max_clock_error_ms is not None):
        parser.error("--input-only requires --keyboard and excludes --max-clock-error-ms")
    if args.max_clock_error_ms is not None and (not math.isfinite(args.max_clock_error_ms) or args.max_clock_error_ms < 0):
        parser.error("Clock tolerance must be finite and nonnegative")
    player = Emulator(args.serial)
    if args.resume:
        player.resume()
    if args.scaled:
        player.check_scaling()
    if args.keyboard:
        player.check_keyboard(args.keyboard == "enabled")
    if not args.input_only:
        player.play()
        if args.scaled:
            player.check_scaling()
        if args.max_clock_error_ms is not None:
            if player.max_clock_error > args.max_clock_error_ms:
                raise SystemExit(f"Audio clock exceeded {args.max_clock_error_ms:g} ms")
            print("GODOT_ANDROID_CLOCK_PASSED", args.max_clock_error_ms, "ms")
