"""Run the Godot player checks serially and require both a clean log and a completed assertion."""

import argparse
from contextlib import closing, contextmanager
from dataclasses import dataclass
import hashlib
import json
import os
from pathlib import Path
import plistlib
import re
import shutil
import sqlite3
import struct
import subprocess
import sys
import tempfile
import time
from zipfile import ZipFile


HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[3]
PROJECT = ROOT / "Godot"
WORK = HERE / ".work"
ERROR = re.compile(r"(?m)^(?:ERROR:|SCRIPT ERROR:|SHADER ERROR:|Unhandled exception)|\]\[E\]")
LABEL = "GODOT_JUDGE_LABEL_INPUT_PASSED"
RESULT = "GODOT_PLAYER_VALIDATION_PASSED"
IMPORT = "GODOT_IMPORT_VALIDATION_PASSED"
SENSOR = "GODOT_SENSOR_VALIDATION_PASSED"
RUNTIME = "GODOT_RUNTIME_INFO_VALIDATION_PASSED"
AUTO = "GODOT_AUTOPLAY_VALIDATION_PASSED"
RECORD = "GODOT_RECORDING_VALIDATION_PASSED"


@dataclass(frozen=True)
class Case:
    """One isolated player process and the assertions that must finish before it exits."""

    marker: str
    flags: str = ""
    graphics: bool = False
    timeout: int = 60
    fps: int = 120


CASES = {
    "scenes": Case("GODOT_SCENES_VALIDATION_PASSED"),
    "search": Case("SEARCH_VALIDATION_PASSED", "--search"),
    "glass": Case("GODOT_BACKDROP_PASSED LiquidGlass", "--quality LiquidGlass", graphics=True),
    "gaussian": Case("GODOT_BACKDROP_PASSED GaussianBlur", "--quality GaussianBlur", graphics=True),
    "outline-all": Case("GODOT_QUALITY_PASSED All", "--quality All", graphics=True),
    "outline-panels": Case("GODOT_QUALITY_PASSED Performance", "--quality Performance", graphics=True),
    "outline-none": Case("GODOT_QUALITY_PASSED None", "--quality None", graphics=True),
    "clip-glass": Case("GODOT_MAIN_CLIP_PASSED", "--quality LiquidGlass --main-clip", graphics=True),
    "clip-none": Case("GODOT_MAIN_CLIP_PASSED", "--quality None --main-clip", graphics=True),
    "fonts": Case("GODOT_FONTS_PASSED", "--fonts", graphics=True),
    "marquee": Case("GODOT_MARQUEE_PASSED", "--marquee", graphics=True),
    "carousel": Case("GODOT_CAROUSEL_VALIDATION_PASSED", "--carousel", graphics=True),
    "reverse-swipe": Case("GODOT_REVERSE_SWIPE_PASSED", "--reverse-swipe", fps=165),
    "collections": Case("GODOT_COLLECTION_VALIDATION_PASSED", "--collections"),
    "import": Case(IMPORT, "--import-chart"),
    "empty-import": Case(IMPORT, "--empty-import"),
    "mobile-cache": Case("GODOT_MOBILE_CACHE_READY", "--mobile-cache"),
    "startup-import": Case("GODOT_STARTUP_IMPORT_VALIDATION_PASSED", "--startup-import"),
    "option-pool": Case("GODOT_OPTION_POOL_PASSED", "--option-pool", graphics=True),
    "settings": Case("GODOT_SETTING_VALIDATION_PASSED", "--settings"),
    "covers": Case("GODOT_COVER_VALIDATION_PASSED", "--covers"),
    "markup": Case("GODOT_MARKUP_VALIDATION_PASSED", "--markup"),
    "preview": Case("GODOT_PREVIEW_VALIDATION_PASSED", "--preview"),
    "runtime": Case(RUNTIME, "--runtime-info"),
    "runtime-hidden": Case(RUNTIME + " hidden", "--hide-runtime"),
    "practice": Case("GODOT_PRACTICE_VALIDATION_PASSED", "--practice"),
    "controls": Case("GODOT_CONTROL_VALIDATION_PASSED", "--controls"),
    "load-errors": Case("GODOT_LOAD_ERROR_VALIDATION_PASSED", "--load-errors"),
    "background": Case("GODOT_BACKGROUND_VALIDATION_PASSED", "--background", timeout=90),
    "mines": Case("GODOT_MINE_VALIDATION_PASSED", "--mines"),
    "fail-skip": Case("GODOT_ENFORCED_VALIDATION_PASSED skip", "--fail-skip"),
    "fail-retry": Case("GODOT_ENFORCED_VALIDATION_PASSED retry", "--fail-retry"),
    "course": Case("GODOT_COURSE_VALIDATION_PASSED force_exit=false", "--course", timeout=190),
    "game-over": Case("GODOT_COURSE_VALIDATION_PASSED force_exit=true", "--game-over"),
    "test": Case("GODOT_SERVICE_VALIDATION_PASSED", "--test-mode"),
    "test-argument": Case("GODOT_SERVICE_VALIDATION_PASSED", "--unseparated"),
    "failures": Case("GODOT_FAILURE_VALIDATION_PASSED", "--failures"),
    "edges": Case("GODOT_EDGE_VALIDATION_PASSED", "--edges"),
    "cabinet": Case("GODOT_CABINET_VALIDATION_PASSED", timeout=90),
    "view-video": Case("GODOT_VIEW_VIDEO_PASSED", "--view-mode --editor-video"),
    "view": Case("GODOT_VIEW_VALIDATION_PASSED", "--view-mode"),
    "tools": Case("GODOT_TOOL_SCENES_PASSED", graphics=True),
    "slide-test": Case("GODOT_SLIDE_TEST_PASSED", "--slide-test"),
    "online": Case("LOOPBACK_VALIDATION_PASSED"),
    "login-skip": Case("GODOT_LOGIN_SKIP_PASSED", "--no-endpoint"),
    "recommend": Case("GODOT_RECOMMEND_VALIDATION_PASSED", "--recommend"),
    "heartbeat": Case("GODOT_HEARTBEAT_VALIDATION_PASSED", "--heartbeat", timeout=390),
    "online-round": Case("LOOPBACK_VALIDATION_PASSED", "--round", timeout=215),
    "online-media": Case("GODOT_ONLINE_MEDIA_VALIDATION_PASSED", "--media", timeout=215),
    "video": Case("VIDEO_VALIDATION_PASSED", "--video"),
    "skin": Case("GODOT_SKIN_VALIDATION_PASSED", "--skin"),
    "skin-mipmaps": Case("GODOT_SKIN_SAMPLING_PASSED limit=false", "--skin-mipmaps", graphics=True),
    "skin-limit": Case("GODOT_SKIN_SAMPLING_PASSED limit=true", "--skin-limit", graphics=True, timeout=90),
    "gauge": Case("GODOT_HUD_VALIDATION_PASSED gauge=true", "--gauge"),
    "timing-hud": Case("GODOT_HUD_VALIDATION_PASSED gauge=false", "--timing-hud"),
    "hide-grades": Case(LABEL, "--hide-grades"),
    "critical-label": Case(LABEL, "--critical-label"),
    "sensors-redgreen": Case(SENSOR, "--sensors-redgreen"),
    "sensors-classic": Case(SENSOR, "--sensors-classic"),
    "sensors-brightness": Case(SENSOR, "--sensors-brightness"),
    "touch-groups": Case("TOUCH_GROUP_VALIDATION_PASSED", "--touch-groups", timeout=90),
    "touch-groups-60": Case("TOUCH_GROUP_VALIDATION_PASSED", "--touch-groups", timeout=90, fps=60),
    "touch-groups-165": Case("TOUCH_GROUP_VALIDATION_PASSED", "--touch-groups", timeout=90, fps=165),
    "player": Case(RESULT, timeout=190),
    "slow-queue": Case(RESULT, "--slow-queue", timeout=190),
    "hold-effects": Case(RESULT, "--hold-effects", graphics=True, timeout=190),
    "library": Case("GODOT_LIBRARY_VALIDATION_PASSED", "--library", timeout=2600),
    "break-detail": Case("GODOT_BREAK_DETAIL_PASSED", "--break-detail", timeout=190),
    "auto": Case(AUTO, "--auto", timeout=190),
    "dj-ring": Case(AUTO, "--dj-ring --rotate --random", timeout=190),
    "dj-touch": Case(AUTO, "--dj-touch --classic --s-random", timeout=190),
    "obs": Case("GODOT_OBS_VALIDATION_PASSED", "--obs"),
    "transition": Case("GODOT_TRANSITION_VALIDATION_PASSED", "--transition", graphics=True),
    "buttons": Case("GODOT_BUTTON_MOTION_PASSED", "--button-motion", graphics=True),
    "layout": Case("GODOT_LAYOUT_VALIDATION_PASSED", "--display-layout", graphics=True),
    "scale-50": Case("GODOT_LAYOUT_VALIDATION_PASSED", "--display-layout --scale-50", graphics=True),
    "scale-75": Case("GODOT_LAYOUT_VALIDATION_PASSED", "--display-layout --scale-75", graphics=True),
    "scale-125": Case("GODOT_LAYOUT_VALIDATION_PASSED", "--display-layout --scale-125", graphics=True),
    "ring-classic": Case("GODOT_RING_FLASH_PASSED classic=true", "--ring-flash Classic", graphics=True),
    "ring-modern": Case("GODOT_RING_FLASH_PASSED classic=false", "--ring-flash Modern", graphics=True),
    "masks": Case("GODOT_MASK_VALIDATION_PASSED", "--masks", graphics=True),
    "pacing": Case("GODOT_PACING_PASSED", "--pacing", graphics=True),
    "gpu-edges": Case("GODOT_EDGE_VALIDATION_PASSED", "--edges", graphics=True),
    "gpu-runtime": Case(RUNTIME, "--runtime-info", graphics=True),
    "gpu-sensors-redgreen": Case(SENSOR, "--sensors-redgreen", graphics=True),
    "gpu-sensors-classic": Case(SENSOR, "--sensors-classic", graphics=True),
    "gpu-sensors-brightness": Case(SENSOR, "--sensors-brightness", graphics=True),
    "record": Case(RECORD, "--record", graphics=True),
    "record-failure": Case("GODOT_RECORD_FAILURE_PASSED", "--record --auto --fail-save", graphics=True, timeout=190),
    "record-status": Case(RECORD, "--record --auto --complete-take", graphics=True, timeout=190),
    "record-minimized": Case(RECORD, "--record --minimize", graphics=True),
    "hardware": Case(RECORD, "--record --hardware --complete-take", graphics=True, timeout=190),
    "view-native": Case("GODOT_VIEW_VIDEO_PASSED", "--view-mode --native-audio --editor-video"),
    "view-peak": Case("GODOT_VIEW_VALIDATION_PASSED", "--view-mode --native-audio --peak-only"),
    "native-audio": Case(RESULT, "--native-audio --clock", timeout=190),
    "native-record": Case(RECORD, "--native-audio --clock --record --complete-take", graphics=True, timeout=190),
}
DEVICE_CASES = {"view-native", "view-peak", "hardware", "native-audio", "native-record"}
SMOKE = ("scenes", "search", "preview", "settings", "import", "player")


def background_engine(engine):
    """Prepare a macOS editor that cannot become active, and the library that keeps it in the background."""
    app = next((path for path in Path(engine).resolve().parents if path.suffix == ".app"), None)
    if sys.platform != "darwin" or app is None:
        return None
    source = HERE / "background_app.m"
    digest = hashlib.sha256(source.read_bytes()).hexdigest()[:12]
    copy = WORK / f"background-{Path(engine).stat().st_mtime_ns}-{digest}" / app.name
    library = copy.parent / "background_app.dylib"
    if not copy.exists():
        with tempfile.TemporaryDirectory(dir=WORK) as temporary:
            staged = Path(temporary) / "engine" / app.name
            staged.parent.mkdir()
            subprocess.run(["xcrun", "clang", "-dynamiclib", "-fobjc-arc", "-framework", "AppKit", "-arch", "arm64",
                            "-arch", "x86_64", "-o", str(staged.parent / library.name), str(source)], check=True)
            subprocess.run(["cp", "-Rc", str(app), str(staged)], check=True)
            info = staged / "Contents/Info.plist"
            values = plistlib.loads(info.read_bytes())
            values["LSUIElement"] = True
            info.write_bytes(plistlib.dumps(values))
            subprocess.run(["codesign", "--force", "--sign", "-", "--preserve-metadata=entitlements", str(staged)],
                           check=True, capture_output=True)
            try:
                staged.parent.rename(copy.parent)
            except OSError:
                # Another driver finished the same copy first.
                if not copy.exists():
                    raise
    return str(copy / Path(engine).resolve().relative_to(app)), str(library)


@contextmanager
def isolated_profile(name, output, env):
    """Mount only the export's original application data when testing with an initially empty library."""
    if name not in {"startup-import", "empty-import", "online-media", "mobile-cache"}:
        yield
        return
    sys.dont_write_bytecode = True
    sys.path.insert(0, str(ROOT / "Tools/Godot"))
    from export_player import mobile_pack

    with tempfile.TemporaryDirectory(dir=output) as temporary:
        root = Path(temporary)
        env["MAJDATA_TEST_PROFILE"] = str(root)
        archive = root / "data.mobile"
        mobile_pack(archive, "Android")
        linked = PROJECT / "Majdata.mobile"
        os.link(archive, linked)
        try:
            yield
        finally:
            if linked.exists() and linked.samefile(archive):
                linked.unlink()


def command(name, case, engine, renderer="mobile"):
    """Build the argument vector without invoking a shell."""
    if name in {"online", "online-round", "online-media", "recommend", "heartbeat"}:
        return [sys.executable, "-B", str(HERE / "online.py"), *case.flags.split()]
    if name == "cabinet":
        return ["dotnet", "run", "--project", str(HERE / "GodotPlayerValidation.csproj")]
    script = {"scenes": "scenes.gd", "tools": "tools.gd"}.get(name, "run.gd")
    driver = ["--rendering-method", renderer, "--audio-driver", "Dummy"] if case.graphics else ["--headless"]
    if "--native-audio" in case.flags:
        # The BASS gain is muted by the profile. A real audio clock must still be present.
        driver = ["--rendering-method", renderer] if case.graphics else ["--display-driver", "headless"]
        audio = {"darwin": "CoreAudio", "win32": "WASAPI"}.get(sys.platform, "PulseAudio")
        driver.extend(["--audio-driver", audio])
    if case.graphics and os.environ.get("MAJDATA_TEST_RENDERING_DRIVER"):
        driver.extend(["--rendering-driver", os.environ["MAJDATA_TEST_RENDERING_DRIVER"]])
    verbose = ["--verbose"] if case.marker == LABEL or name in {"break-detail", "slow-queue", "hold-effects", "mines", "game-over"} else []
    # The source also accepts its modes without Godot's separator.
    launch = ["--test-mode"] if name == "test-argument" else []
    return [engine, *driver, *verbose, *launch, "--max-fps", str(case.fps), "--path", str(PROJECT),
            "--script", str(HERE / script), "--", *case.flags.split()]


def validate(name, case, log):
    """Catch Godot script failures even on engine versions that return a zero exit code."""
    if name == "record-failure":
        error = "][E][FFmpegRecorder]Recording finalization failed:"
        if log.count(error + " System.IO.IOException:") != 1 or "MP4, video and PCM retained" not in log or AUTO not in log:
            raise ValueError("missing the expected recording failure or completed return to List")
        log = log.replace(error, "][expected][FFmpegRecorder]Recording finalization failed:", 1)
    if name == "failures":
        expected = ["ERROR: Cannot open file 'res://Scenes/99.tscn'.", "ERROR: Failed loading resource: res://Scenes/99.tscn.",
                    "][E][PlayerSession]Could not load 99 (CantOpen)."]
        if sys.platform != "win32":
            expected.append("][E][SkinManager]System.UnauthorizedAccessException:")
        for error in expected:
            if log.count(error) != 1:
                raise ValueError(f"expected one report of {error}")
            log = log.replace(error, "[expected]")
    if "--editor-video" in case.flags:
        # The unreadable movie is reported by the decoder, its session and the preview.
        missing = r"\]\[E\](?:\[FFmpeg\]\[(?:Decoder|Session)\][^:\n]+: |System\.InvalidOperationException: )Find video stream: "
        if len(re.findall(missing, log)) != 3:
            raise ValueError("the unreadable movie was not logged once")
        log = re.sub(missing, "][expected]", log)
    if name == "tools":
        error = "ERROR: [FFmpegTest] Native GPU video playback is unavailable."
        if log.count(error) != 1:
            raise ValueError("the unavailable native frames were not logged once")
        log = log.replace(error, error.replace("ERROR", "Expected"))
    if name == "slide-test":
        error = '][E][SlideTestManager]System.ArgumentException: No predefined slide table is named "line9".'
        if log.count(error) != 1:
            raise ValueError("the unknown slide table was not logged once")
        log = log.replace(error, error.replace("[E]", "[expected]"))
    if name == "load-errors":
        # An unreadable track and an invalid chart must reach the log and stay on screen.
        for tag, count in (("TrackDecoder", 1), ("GameScene", 3)):
            if log.count(f"][E][{tag}]") != count:
                raise ValueError(f"expected {count} logged loading errors from {tag}")
            log = log.replace(f"][E][{tag}]", f"][expected][{tag}]")
        # The note loader reports the slide chain itself, then the round reports the failed task.
        for error in ("System.IndexOutOfRangeException:", "System.AggregateException:"):
            if log.count(f"][E]{error}") != 1:
                raise ValueError(f"expected one {error}")
            log = log.replace(f"][E]{error}", f"][expected]{error}")
        # The list and its preview also report the two broken files.
        log = re.sub(r"\]\[E\](FileFormat$|\[MajSimai\]Failed to parse chart 1 .* of \"Syntax\")", r"][expected]\1", log, flags=re.MULTILINE)
    if ERROR.search(log):
        raise ValueError("engine or application error")
    if not re.search("^" + re.escape(case.marker) + r"(?:\s|$)", log, re.MULTILINE):
        raise ValueError(f"missing {case.marker}")
    if name == "pacing":
        driver = re.search(r"(?m)^GODOT_PACING_PASSED (\S+)", log)
        if driver is None:
            raise ValueError("Missing rendering driver in the pacing report")
        measured = driver.group(1)
        requested = os.environ.get("MAJDATA_TEST_RENDERING_DRIVER")
        if requested and requested != measured:
            raise ValueError(f"Requested {requested} but the host used {measured}")
        changes = re.findall(r"\[VulkanLowLatencyVSync\]Frame pacing (started|stopped)", log)
        expected = ["started", "stopped", "started"] if measured == "vulkan" else []
        if changes != expected:
            raise ValueError(f"Unexpected pacing changes on {measured} {changes}")
    if name == "hold-effects":
        play = log.rsplit("[Game] 39 notes,", 1)[-1]
        changes = re.findall(r"(?m)^\[HoldClip\] Hold_Effect (\d+)", play)
        if changes != ["1", "0", "1", "0"]:
            raise ValueError(f"Unexpected visible hold particle counts {changes}")
        heads_and_tails = play.count("[JudgeSprite] Hold ")
        scored = len(re.findall(r"(?m)^\[Judgment\] .* Hold ", play))
        if (heads_and_tails, scored) != (8, 4):
            raise ValueError(f"Expected eight hold labels and four judgments, received {heads_and_tails} and {scored}")
    if name == "mines":
        # The slide displayer has no mine rule. The touch displayer hides an avoided mine.
        labels = re.findall(r"(?m)^\[JudgeSprite\] (\w+) \S+ (\S+)", log)
        if sorted((kind, label != "-") for kind, label in labels) != [("Slide", True), ("Tap", True), ("Tap", True), ("Touch", False), ("Touch", True)]:
            raise ValueError(f"Unexpected displays for avoided mines {labels}")
        # Only a completed touch starts the firework, even though the first tap carries the same mark.
        fireworks = re.findall(r"(?m)^\[Firework\] (\S+) (\S+)", log)
        if len(fireworks) != 1 or float(fireworks[0][0]) <= 0 or float(fireworks[0][1]) <= 0:
            raise ValueError(f"Unexpected fireworks {fireworks}")
    if name == "game-over":
        # The note which ends the course is also displayed.
        judged = len(re.findall(r"(?m)^\[Judgment\] ", log))
        displayed = log.count("[JudgeSprite] ")
        if judged == 0 or displayed != judged:
            raise ValueError(f"Expected a display for all {judged} judgments, received {displayed}")
    if name == "slow-queue":
        # Only the complete second play counts. The first is canceled by the ordinary player test.
        play = log.rsplit("[Game] 39 notes,", 1)[-1]
        entries = re.findall(r"(?m)^\[Pool\] (\w+) ([-0-9.]+) at ([-0-9.]+)", play)
        if len(entries) != 39 or "[ObjectCounter] Judged 39/39" not in play:
            raise ValueError("The original pool or counter missed a note")
        for kind in ("Tap", "Hold", "Touch", "Slide"):
            leads = [float(timing) - float(start) for note, timing, start in entries if note == kind]
            if not leads or max(leads) <= 2.2:
                raise ValueError(f"{kind} did not activate at its slow-speed appearance time")
        if "No more Note can use" in play or "No more EachLine can use" in play:
            raise ValueError("A source note pool was exhausted")
    if name == "login-skip" and "[Scene] Login" not in log:
        raise ValueError("Online play must reach List through the login scene")
    if name == "break-detail" and RESULT not in log:
        raise ValueError("The break test did not check the saved result")
    if name == "scenes":
        sources = {file.relative_to(ROOT / "Assets/Scenes").with_suffix(".tscn")
                   for file in (ROOT / "Assets/Scenes").rglob("*.unity")}
        converted = {file.relative_to(PROJECT / "Scenes") for file in (PROJECT / "Scenes").rglob("*.tscn")}
        if sources != converted:
            raise ValueError(f"scene mismatch {sources ^ converted}")
        for script in ("refresh_scenes.py", "convert_test_scenes.py"):
            subprocess.run([sys.executable, "-B", ROOT / "Tools/Godot" / script, "--check"], check=True, stderr=subprocess.DEVNULL)
    if case.marker == LABEL:
        labels = re.findall(r"^\[JudgeSprite\] Tap \S+ (\S+) (\S+)", log, re.MULTILINE)
        if len(labels) != 3 or "[HitClip] A4 tapEffect" not in log:
            raise ValueError("missing judgment sprites or exported hit animation")
        if name == "hide-grades" and any(grade != "-" for grade, _ in labels):
            raise ValueError("grade sprite was shown when disabled")
        if name == "critical-label" and labels[0][0] != "JudgeTextSkins/judge_text_cPerfect.png":
            raise ValueError("critical perfect label not shown")
        if not labels[1][1].endswith("/fast.png") or not labels[2][1].endswith("/late.png"):
            raise ValueError("fast or late label missing")
    if name == "cabinet" and "PIPE_LED_PASSED" not in log:
        raise ValueError("missing named pipe LED response")
    if name.startswith("native-"):
        if "[Offset] cannot decode" in log or "[Offset] Δ=" not in log:
            raise ValueError("the original automatic offset analyzer did not receive decoded PCM")
        if "PreRollAudioSample, answer=True" not in log or "[Validation] Native pre-roll" not in log:
            raise ValueError("the native playback path was not exercised")
        offsets = [abs(float(value)) for value in re.findall(r"^\[Validation\] Audio .* diff (\S+)", log, re.MULTILINE)]
        if len(offsets) != 7 or max(offsets) > 0.05:
            raise ValueError(f"unexpected music clock deviations {offsets}")
    if name == "record-status" and ("GODOT_INDICATOR_ROTATION_PASSED" not in log or AUTO not in log):
        raise ValueError("missing recording and modifier rotation")
    if name in {"hardware", "native-record"} and "GODOT_RECORD_STATUS_PASSED" not in log:
        raise ValueError("missing the recording outcome on the result screen")
    if name in {"hardware", "native-record"} and RESULT not in log:
        raise ValueError("capture stopped before the result")


def check_timeline(name, log):
    """Require genuine, sustained capture regardless of whether a muxer returned success."""
    complete = name in {"hardware", "native-record", "record-status"}
    interval = 87.824 if complete else 4.5
    count = re.search(r"\[PlayerCapture\]Encoded (\d+) frames, (\d+) source gaps\.", log)
    if not count:
        raise ValueError("missing final encoder statistics")
    frames, gaps = map(int, count.groups())
    if frames < 24 * interval or gaps > frames / 4:
        raise ValueError(f"insufficient recording coverage ({frames} frames, {gaps} missing)")
    if name == "hardware" and "backend=Hardware" not in log:
        raise ValueError("the hardware encoder was not opened")
    return frames, interval


def atoms(data):
    """Walk the boxes in a finalized MP4 container, including extended-size boxes."""
    offset = 0
    while offset < len(data):
        if offset + 8 > len(data):
            raise ValueError("truncated MP4 box header")
        size, tag = struct.unpack_from(">I4s", data, offset)
        header = 8
        if size == 1:
            size = struct.unpack_from(">Q", data, offset + 8)[0]
            header = 16
        if not size:
            size = len(data) - offset
        if size < header or size > len(data) - offset:
            raise ValueError(f"invalid MP4 box {tag}")
        yield tag, data[offset + header:offset + size]
        offset += size


def verify_take(path, frames, interval, log):
    """Read the real track sample tables, and count decoded video frames when ffprobe is available."""
    def child(contents, name):
        for tag, data in atoms(contents):
            if tag == name:
                return data
        raise ValueError(f"missing {name!r} in finalized MP4")

    movie = child(memoryview(path.read_bytes()), b"moov")
    tracks = {}
    for tag, track in atoms(movie):
        if tag != b"trak":
            continue
        media = child(track, b"mdia")
        kind = bytes(child(media, b"hdlr")[8:12])
        header = child(media, b"mdhd")
        if header[0] == 1:
            scale, length = struct.unpack_from(">IQ", header, 20)
        else:
            scale, length = struct.unpack_from(">II", header, 12)
        table = child(child(media, b"minf"), b"stbl")
        count = struct.unpack_from(">I", child(table, b"stsz"), 8)[0]
        if not scale or not count or length / scale < interval:
            raise ValueError(f"incomplete {kind!r} stream ({count} samples, {length}/{scale} seconds)")
        tracks[kind] = (count, length / scale)
    if b"vide" not in tracks or b"soun" not in tracks:
        raise ValueError("recording is missing video or audio")
    samples, video = tracks[b"vide"]
    _, audio = tracks[b"soun"]
    if samples != frames or samples < video * 24 or abs(video - audio) > 0.5:
        raise ValueError(f"MP4 coverage mismatch ({samples}/{frames} frames, video {video:.3f}s audio {audio:.3f}s)")
    probe = shutil.which("ffprobe")
    if probe:
        result = subprocess.run([probe, "-v", "error", "-select_streams", "v:0", "-count_frames",
                                 "-show_entries", "stream=nb_read_frames", "-of", "csv=p=0", str(path)],
                                capture_output=True, text=True, timeout=60)
        if result.returncode or result.stderr.strip() or result.stdout.strip() != str(samples):
            raise ValueError(f"decoder did not confirm all {samples} video frames")
    ffmpeg = shutil.which("ffmpeg")
    if ffmpeg:
        # Check the actual picture after the window has disappeared. Re-encoding a frozen
        # viewport for the full song would still satisfy the stream-duration checks.
        result = subprocess.run([ffmpeg, "-nostdin", "-v", "error", "-i", str(path), "-an", "-sn",
                                 "-vf", "fps=2,scale=64:64", "-f", "framehash", "-"],
                                capture_output=True, text=True, timeout=60)
        hashes = [line.split(",")[-1].strip() for line in result.stdout.splitlines() if line and not line.startswith("#")]
        moving = hashes[5:11] if interval < 10 else hashes[10:-12]
        if result.returncode or len(set(moving)) < max(3, len(moving) // 2):
            raise ValueError(f"captured picture stopped changing ({len(set(moving))} distinct samples)")
    with log.open("a", encoding="utf-8") as stream:
        stream.write(f"\n[Validation] MP4 video {video:.3f}s, audio {audio:.3f}s, {samples} frames, decoded={bool(probe)}, movement={bool(ffmpeg)}\n")


def verify_mobile_cache(cmd, env, log):
    """Check immutable pack repairs separately from original mobile resource upgrade policy."""
    profile = Path(env["MAJDATA_TEST_PROFILE"])
    cache = profile / "Cache/Mobile"
    player = profile / "player"
    player.mkdir()
    staging = player / "ExtStreamingAssets.extracting-v2"
    staging.mkdir()
    (staging / "interrupted").touch()
    extracted = player / "ExtStreamingAssets"
    skin = player / "Skins/default"
    changed = "Skins/default/SubBackgourd.png"
    tap = "Skins/default/TapSkins/tap.png"
    marker = extracted / ".pending-managed-asset-moves"
    with ZipFile(profile / "data.mobile") as pack:
        for name in ("LICENSE", "ThirdParty/SkiaForUnity/LICENSE", "ThirdParty/SkiaForUnity/THIRD-PARTY-NOTICES"):
            if pack.read("Licenses/" + name) != (ROOT / name).read_bytes():
                raise ValueError(f"Original notice did not survive export: {name}")
        source = pack.read("Licenses/SOURCE.txt").decode("utf-8")
        if os.path.relpath(ROOT, profile) not in source or "APK or Xcode project" not in source:
            raise ValueError("The mobile source reference must resolve from the local export directory")
        manifest = json.loads(pack.read("ResourceUpdate/V2ResourceHashes.json"))
        hashes = manifest["files"]
        if not hashes or set(hashes) != {name for name in pack.namelist() if name.startswith("Assets/")}:
            raise ValueError("The mobile manifest does not cover its source files")
        for name in hashes:
            if not (cache / name).resolve().is_relative_to(cache.resolve()):
                raise ValueError("Unexpected mobile extraction path")
            if hashlib.sha256(pack.read(name)).hexdigest() != hashes[name]:
                raise ValueError(f"Invalid source digest for {name}")
        manifests = "Assets/Resources/ResourceUpdate/"
        streaming = json.loads(pack.read(manifests + "V2ResourceHashes.json"))["files"]
        original = json.loads(pack.read(manifests + "V1ResourceHashes.json"))["files"]
        updates = json.loads(pack.read(manifests + "V1ToV2Diff.json"))["files"]
        prefix = "Assets/StreamingAssets/"
        selected = {name[len(prefix):]: digest for name, digest in hashes.items() if name.startswith(prefix)}
        if streaming != selected or not set(original).issubset(selected) or not set(updates).issubset(selected):
            raise ValueError("Player manifests do not describe the exported streaming assets")
        if changed not in updates or "SFX/calibrate.ogg" not in updates:
            raise ValueError("Missing original migration cases for the skin and calibration sound")
        if any(name.lower().startswith(("maicharts/", "voice/")) or "xxlb" in name.lower() for name in selected):
            raise ValueError("Unexpected protected or local content in the mobile pack")
    for count in (len(hashes), 2, 0):
        if count == 2:
            # Only touch the harness's new private directory, never the checkout or player profile.
            lang = cache / "Assets/Resources/Langs"
            (lang / "en-US.json").unlink()
            damaged = lang / "ja-JP.json"
            data = bytearray(damaged.read_bytes())
            data[6] ^= 1
            damaged.write_bytes(data)
            # Simulate a crash between extraction and the move into the user-managed skin root.
            shutil.copyfile(player / tap, player / changed)
            (extracted / "Skins").mkdir(exist_ok=True)
            skin.rename(extracted / "Skins/default")
            marker.touch()
            (extracted / "MovieBG/GameOver.webm").unlink()
            (extracted / "SFX/calibrate.ogg").unlink()
        elif count == 0:
            # An intentional user deletion must survive a later check even for a changed official file.
            (player / changed).unlink()
        result = subprocess.run(cmd, cwd=ROOT, env=env, capture_output=True, text=True, timeout=45)
        text = result.stdout + result.stderr
        log.write(text.encode())
        if result.returncode or f"[MobileAssets] Installed {count} resources." not in text:
            raise ValueError(f"Expected {count} installed resources")
        validate("mobile-cache", CASES["mobile-cache"], text)
        # The harness closes the window in Title as soon as the original score store is being created.
        database = (player / "MajScores.db").as_uri()
        with closing(sqlite3.connect(database + "?mode=ro", uri=True)) as connection:
            tables = {name for name, in connection.execute("SELECT name FROM sqlite_master WHERE type='table'")}
            missing = {"MajScores", "LevelScores", "JudgeInfoRecords", "ScoreMigrations"} - tables
            if missing or connection.execute("PRAGMA quick_check").fetchone() != ("ok",):
                raise ValueError(f"Incomplete score store after closing Title, missing {sorted(missing)}")
        for name, expected in hashes.items():
            if hashlib.sha256((cache / name).read_bytes()).hexdigest() != expected:
                raise ValueError(f"Wrong cached contents for {name}")
        if marker.exists() or staging.exists() or (extracted / "Skins/default").exists():
            raise ValueError("The source mobile import or pending move did not finish")
        for name, expected in streaming.items():
            destination = (player if name.startswith("Skins/") else extracted) / name
            if name == changed and count == 0:
                if destination.exists():
                    raise ValueError("A player-deleted skin file was restored")
                continue
            if name == changed and count == 2:
                expected = streaming[tap]
            if not destination.is_file() or hashlib.sha256(destination.read_bytes()).hexdigest() != expected:
                raise ValueError(f"Incorrect installed, recovered or customized resource: {name}")
        if list(cache.rglob("*.tmp")) or list(extracted.rglob("*.tmp")):
            raise ValueError("Incomplete atomic writes in the temporary resource profile")
        log.write(f"[Validation] Installed {count} cache files, verified {len(streaming)} extracted paths.\n".encode())


def library_charts():
    """Read the original Simai metadata to independently enumerate every advertised difficulty."""
    original = ROOT / "Assets/StreamingAssets/MaiCharts/Original"
    titles = {}
    for source in sorted(original.glob("*/maidata.txt")):
        content = source.read_text(encoding="utf-8-sig")
        title = re.search(r"(?m)^&title=(.+)$", content)
        indices = re.findall(r"(?m)^&lv_([1-7])=[^\n]+$", content)
        data = set(re.findall(r"(?m)^&inote_([1-7])=", content))
        if not title or not indices or not set(indices).issubset(data):
            raise ValueError(f"Invalid original chart metadata in {source.parent.name}")
        song = title.group(1).strip()
        levels = ("Easy", "Basic", "Advance", "Expert", "Master", "Re:Master", "UTAGE")
        if song in titles or len(set(indices)) != len(indices):
            raise ValueError(f"Duplicate selection in {source.parent.name}")
        titles[song] = [levels[int(index) - 1] for index in indices]
    if not titles:
        raise ValueError("The original chart collection is missing")
    return titles


def validate_library(log, song, levels):
    """Compare the actual game, result and visible count for each difficulty with the chart list."""
    loaded = re.findall(r"(?m)^\[Game\] (\d+) notes,", log)
    results = re.findall(r"(?m)^\[Result\] " + re.escape(song) +
                         r" (\S+) CP=(\d+) P=0 Great=0 Good=0 Miss=0 DX=(\d+)/(\d+) Accuracy=(\d+[.,]\d+)%", log)
    returns = re.findall(r"(?m)^GODOT_LIBRARY_ROUND " + re.escape(song) + r" (\S+) (\d+)$", log)
    if sorted(level for level, _ in returns) != sorted(levels):
        raise ValueError(f"Missing or repeated selection for {song}")
    if len(loaded) != len(levels) or len(results) != len(levels):
        raise ValueError(f"Unexpected gameplay or result count for {song}")
    for total, (level, critical, dx, maximum, rate), (display, visible) in zip(loaded, results, returns):
        if level != display.replace(":", "") or total != critical or visible != critical:
            raise ValueError(f"Judgments do not match loaded notes for {song} {display}")
        if dx != maximum or int(dx) != 3 * int(total) or float(rate.replace(",", ".")) < 100:
            raise ValueError(f"Unexpected automatic score for {song} {display}")


def run_case(name, engine, output, renderer="mobile", song=None, levels=None, foreground=False):
    """Run a single case with unshared settings and output logs."""
    case = CASES[name]
    env = {key: value for key, value in os.environ.items() if not key.startswith("MAJDATA_TEST_")}
    env["GODOT"] = engine
    if "MAJDATA_TEST_CAPTURE" in os.environ:
        env["MAJDATA_TEST_CAPTURE"] = os.environ["MAJDATA_TEST_CAPTURE"]
    if song:
        env["MAJDATA_TEST_SONG"] = song
        env["MAJDATA_TEST_LEVELS"] = ",".join(levels)
    logfile = output / (name + ".log")
    background = background_engine(engine) if case.graphics and not foreground else None
    if background:
        engine, env["DYLD_INSERT_LIBRARIES"] = background
        env["MAJDATA_TEST_BACKGROUND"] = "1"
    with isolated_profile(name, output, env), tempfile.TemporaryDirectory(dir=output) as scratch:
        recording = Path(scratch) / "capture.mp4"
        if case.marker == RECORD:
            env["MAJDATA_TEST_RECORDING"] = str(recording)
        env["MAJDATA_TEST_TIMEOUT"] = str(case.timeout)
        with logfile.open("wb") as stream:
            if name == "mobile-cache":
                verify_mobile_cache(command(name, case, engine, renderer), env, stream)
                return
            arguments = command(name, case, engine, renderer)
            if background:
                # The window opens small in the corner. background_window.gd restores its size out of sight.
                arguments[1:1] = ["--resolution", "64x64", "--position", "30000,30000"]
            result = subprocess.run(arguments, cwd=ROOT, env=env,
                                    stdout=stream, stderr=subprocess.STDOUT, timeout=case.timeout)
        if result.returncode:
            raise ValueError(f"exit code {result.returncode}")
        log = logfile.read_text(encoding="utf-8", errors="replace")
        validate(name, case, log)
        if song:
            validate_library(log, song, levels)
        if case.marker == RECORD:
            # A blocking readback is only correct on the renderer without a rendering device.
            if f"Asynchronous GPU readback: {renderer != 'gl_compatibility'}." not in log:
                raise ValueError("recording used the wrong GPU readback path")
            frames, interval = check_timeline(name, log)
            verify_take(recording, frames, interval, logfile)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--renderer", choices=("mobile", "gl_compatibility"), default="mobile",
                        help="Rendering method for graphical cases")
    parser.add_argument("--foreground", action="store_true",
                        help="Show the windows of graphical cases on macOS instead of keeping them in the screen corner")
    group = parser.add_mutually_exclusive_group()
    group.add_argument("--all", action="store_true", help="Run every portable case and the desktop graphics cases")
    group.add_argument("--headless", action="store_true", help="Run all checks that do not need a window")
    group.add_argument("--graphics", action="store_true", help="Run the desktop GPU checks and software recording")
    group.add_argument("--case", nargs="+", choices=CASES, help="Run specific cases. Hardware recording is opt-in")
    parser.add_argument("--song", action="append", help="Limit --case library to this exact original title. Repeatable")
    args = parser.parse_args()
    if args.song and args.case != ["library"]:
        parser.error("--song requires --case library")
    engine = shutil.which(os.environ.get("GODOT", "godot"))
    if not engine:
        parser.error("Set GODOT to the Godot 4.8 .NET executable")
    if (PROJECT / "Majdata.mobile").exists():
        parser.error("A mobile pack is in use. Finish the export before running validation")
    if args.all or args.headless or args.graphics:
        names = [key for key, case in CASES.items()
                 if key != "library" and key not in DEVICE_CASES and (args.all or args.graphics == case.graphics)]
    else:
        names = args.case or SMOKE
    WORK.mkdir(parents=True, exist_ok=True)
    output = Path(tempfile.mkdtemp(prefix="validation-", dir=WORK))
    print(f"Logs in {output}", flush=True)
    # Some editor versions return success for a GDScript parse failure.
    for script in ("run.gd", "scenes.gd", "obs.gd"):
        check = subprocess.run([engine, "--headless", "--path", str(PROJECT), "--check-only",
                                "--script", str(HERE / script)], cwd=ROOT, stdout=subprocess.PIPE,
                               stderr=subprocess.STDOUT, timeout=30, text=True)
        if check.returncode or ERROR.search(check.stdout):
            print(check.stdout)
            return 1
    jobs = []
    for name in names:
        if name != "library":
            jobs.append((name, output, None, None))
            continue
        charts = library_charts()
        if args.song and not set(args.song).issubset(charts):
            parser.error("Unknown song. Available titles are " + ", ".join(charts))
        for index, (song, levels) in enumerate(charts.items(), 1):
            if args.song and song not in args.song:
                continue
            folder = output / f"song-{index:02d}"
            folder.mkdir()
            jobs.append((name, folder, song, levels))
    failures = []
    for name, folder, song, levels in jobs:
        label = f"{name} {song} ({len(levels)} charts)" if song else name
        started = time.monotonic()
        try:
            run_case(name, engine, folder, args.renderer, song, levels, args.foreground)
        except (ValueError, OSError, RuntimeError, struct.error, subprocess.TimeoutExpired) as error:
            failures.append(name)
            print(f"FAIL {label} ({error})", flush=True)
        else:
            print(f"PASS {label} ({time.monotonic() - started:.1f}s)", flush=True)
    print(f"Passed {len(jobs) - len(failures)} of {len(jobs)}")
    return int(bool(failures))


if __name__ == "__main__":
    raise SystemExit(main())
