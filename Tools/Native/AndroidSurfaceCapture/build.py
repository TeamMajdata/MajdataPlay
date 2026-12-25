"""Build the preloaded Android capture plug-in with the project's Unity SDK and FFmpeg binaries."""
import argparse
import hashlib
import os
from pathlib import Path
import platform
import re
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
PLUGINS = ROOT / "Assets/Plugins/MajdataPlay"
FFMPEG = PLUGINS / "FFmpeg"
UNITY_VERSION = (ROOT / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()[0].split()[-1]
TARGETS = {"arm64-v8a": "aarch64", "armeabi-v7a": "armv7a"}
NAME = "libMajSurfaceCapture.so"


def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            result.update(chunk)
    return result.hexdigest()


def check_libraries(path):
    for lib in ("avcodec", "avformat", "avutil"):
        file = path / ("lib" + lib + ".so")
        if not file.is_file():
            raise SystemExit(f"Missing library {file}. Fetch MajFFmpeg LFS objects first.")
        with file.open("rb") as stream:
            if stream.read(4) != b"\x7fELF":
                raise SystemExit(f"Expected an Android ELF library at {file}. Fetch MajFFmpeg LFS objects first.")
        tracked = FFMPEG / "Native/Android" / path.name / file.name
        if tracked.stat().st_size < 256:
            oid = re.search(r"oid sha256:([a-f0-9]{64})", tracked.read_text())
            if not oid or digest(file) != oid.group(1):
                raise SystemExit(f"{file} does not match the pinned LFS object.")
        elif not file.samefile(tracked) and digest(file) != digest(tracked):
            raise SystemExit(f"{file} differs from the checked-out library.")


def verify_plugin(toolchain, file):
    """Validate Android ABI, dynamic dependencies, exported entry points and page alignment."""
    suffix = ".exe" if platform.system() == "Windows" else ""
    elf = subprocess.check_output([toolchain / ("llvm-readelf" + suffix), "-Whld", file], text=True)
    symbols = subprocess.check_output([toolchain / ("llvm-nm" + suffix), "-D", "--defined-only", file], text=True)
    expected = {"UnityPluginLoad", "UnityPluginUnload", "MajSurfaceCallback", "MajSurfacePrepare",
                "MajSurfaceOpen", "MajSurfaceState", "MajSurfaceClose", "MajSurfaceReadLog",
                "MajSurfaceWritten"}
    actual = {line.split()[-1] for line in symbols.splitlines() if line.strip()}
    if actual != expected:
        raise SystemExit(f"Unexpected export set in {file}: {actual ^ expected}")
    abi = file.parent.name
    machine = "AArch64" if abi == "arm64-v8a" else "ARM"
    if not re.search(r"Machine:\s+" + machine + r"\s", elf):
        raise SystemExit(f"Incorrect architecture for {abi}.")
    alignment = [int(line.split()[-1], 16) for line in elf.splitlines() if line.lstrip().startswith("LOAD ")]
    if not alignment or min(alignment) < 16384:
        raise SystemExit(f"LOAD alignment below 16 KiB in {file}.")
    for dependency in ("libvulkan.so", "libavcodec.so", "libavformat.so", "libavutil.so"):
        if "[" + dependency + "]" not in elf:
            raise SystemExit(f"Missing dependency {dependency} in {file}.")



def main():
    parser = argparse.ArgumentParser(description=__doc__)
    default = Path("/Applications/Unity/Hub/Editor") / UNITY_VERSION
    parser.add_argument("--unity", type=Path, default=os.environ.get("UNITY_EDITOR_ROOT", default),
                        help="Unity Hub editor version directory, including PlaybackEngines")
    parser.add_argument("--libraries", type=Path, default=FFMPEG / "Native/Android")
    parser.add_argument("--output", type=Path, default=PLUGINS / "Rendering/Native/Android")
    parser.add_argument("--check", action="store_true", help="Compare built libraries without replacing Unity assets")
    args = parser.parse_args()
    mac = platform.system() == "Darwin"
    host = {"Darwin": "darwin", "Linux": "linux", "Windows": "windows"}[platform.system()]
    editor = args.unity if mac else args.unity / "Editor/Data"
    api = args.unity / "Unity.app/Contents/PluginAPI" if mac else editor / "PluginAPI"
    ndk = editor / "PlaybackEngines/AndroidPlayer/NDK"
    cxx = ndk / "toolchains/llvm/prebuilt" / (host + "-x86_64") / "bin" / ("clang++.exe" if host == "windows" else "clang++")
    if not cxx.exists() or not (api / "IUnityGraphicsVulkan.h").exists():
        parser.error(f"Install Unity {UNITY_VERSION} with Android NDK or specify --unity")
    headers = FFMPEG / "ThirdParty~/FFmpeg.AutoGen/FFmpeg/include"
    for abi in TARGETS:
        check_libraries(args.libraries / abi)
    with tempfile.TemporaryDirectory() as scratch:
        binaries = []
        for abi, arch in TARGETS.items():
            target = f"{arch}-linux-android" + ("eabi" if arch == "armv7a" else "") + "25"
            output = Path(scratch) / abi / NAME
            output.parent.mkdir()
            subprocess.run([
                cxx, "--target=" + target, "-std=c++17", "-O2", "-fPIC", "-shared",
                "-fvisibility=hidden", "-fvisibility-inlines-hidden", "-static-libstdc++",
                "-Wall", "-Wextra", "-Werror", "-Wno-missing-field-initializers",
                "-I", api, "-I", headers, HERE / "src/UnitySurface.cpp", "-L", args.libraries / abi,
                "-Wl,--no-undefined", "-Wl,--exclude-libs,ALL", "-Wl,-z,max-page-size=16384",
                "-Wl,-soname," + NAME, "-Wl,--strip-all", "-lvulkan", "-landroid", "-llog",
                "-lavformat", "-lavcodec", "-lavutil", "-lm", "-o", output,
            ], check=True)
            verify_plugin(cxx.parent, output)
            binaries.append((output, args.output / abi / NAME))
        for binary, destination in binaries:
            if args.check:
                if not destination.exists() or digest(binary) != digest(destination):
                    raise SystemExit(f"Rebuilt plugin does not match {destination}.")
            else:
                destination.parent.mkdir(parents=True, exist_ok=True)
                destination.write_bytes(binary.read_bytes())
            print(destination, digest(destination))


if __name__ == "__main__":
    main()
