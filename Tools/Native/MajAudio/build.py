#!/usr/bin/env python3
"""Tests MajAudio on the host and builds its library for the host or for OpenHarmony (arm64)."""
import argparse
import concurrent.futures
import json
import os
from pathlib import Path
import platform
import re
import shutil
import subprocess
import sys
import tempfile
import time

HERE = Path(__file__).resolve().parent
REPOSITORY = HERE.parents[2]
FFMPEG = REPOSITORY / "Assets/Plugins/MajdataPlay/FFmpeg"
FFMPEG_HEADERS = FFMPEG / "ThirdParty~/FFmpeg.AutoGen/FFmpeg/include"
OHOS_OUTPUT = REPOSITORY / "Assets/Plugins/OpenHarmony/MajAudio/arm64-v8a"
OHOS_LIBRARY = "libMajAudio.so"
OHOS_TRIPLE = "aarch64-linux-ohos"
# OpenHarmony 5.0.1, the oldest system the game supports. Newer functions must be looked up with dlsym.
OHOS_MINIMUM_API = 13
OHOS_PAGE_SIZE = 0x4000
OHOS_SYSTEM_LIBRARIES = {"libc.so", "libohaudio.so", "libqos.so", "libhilog_ndk.z.so"}
# The C library exports these for compilers and C++ runtimes, so no header declares them.
C_LIBRARY_RUNTIME_HOOKS = {"__cxa_finalize", "__cxa_atexit", "__cxa_thread_atexit_impl", "__stack_chk_fail", "__stack_chk_guard"}
TEST_TIMEOUT_SECONDS = 600

COMMON_FLAGS = ["-std=c++17", "-Wall", "-Wextra", "-Werror", "-fno-exceptions", "-fno-rtti", "-fPIC", "-pthread",
                "-fvisibility=hidden", "-fvisibility-inlines-hidden", "-I" + str(HERE / "include"),
                "-I" + str(HERE / "src"), "-isystem", str(FFMPEG_HEADERS)]
LIBRARY_FLAGS = ["-O3", "-DNDEBUG"]
SANITIZER_FLAGS = {"address": ["-fsanitize=address,undefined"], "thread": ["-fsanitize=thread"]}


def fail(message):
    raise SystemExit("build: " + message)


def run(command):
    """Runs a command and returns its output, or ends the program with it."""
    result = subprocess.run([str(part) for part in command], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if result.returncode != 0:
        fail(f"command failed: {' '.join(map(str, command))}\n{result.stdout}")
    return result.stdout


def compile_all(compiler, flags, sources, work):
    """Compiles sources in parallel. Returns the objects and prints the errors of the others."""
    def compile_one(source):
        target = work / (source.stem + ".o")
        result = subprocess.run([str(compiler), *flags, "-c", str(source), "-o", str(target)],
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        return source, target if result.returncode == 0 else None, result.stdout

    work.mkdir(parents=True, exist_ok=True)
    objects, failures = {}, []
    with concurrent.futures.ThreadPoolExecutor(os.cpu_count()) as pool:
        for source, target, output in pool.map(compile_one, sources):
            if target is None:
                failures.append(source)
                print(f"FAILED to compile {source.relative_to(HERE)}\n{output}")
            else:
                objects[source] = target
    return objects, failures


def host_compiler():
    return shutil.which("clang++") or fail("clang++ is not installed")


def host_ffmpeg_directory():
    if sys.platform == "darwin":
        return FFMPEG / "Native/macOS" / ("arm64" if platform.machine() == "arm64" else "x86_64")
    return FFMPEG / "Native/Linux/x86_64"


# ----------------------------------------------------------------------------------------------------------------- Tests

def run_tests(names, sanitizer):
    tests = sorted((HERE / "tests").glob("test_*.cpp"))
    if names:
        wanted = {name if name.startswith("test_") else "test_" + name for name in names}
        unknown = wanted - {test.stem for test in tests}
        if unknown:
            fail("no such test: " + ", ".join(sorted(unknown)))
        tests = [test for test in tests if test.stem in wanted]
    if not tests:
        fail("there are no tests")

    compiler = host_compiler()
    flags = [*COMMON_FLAGS, "-O2", "-g", "-fno-omit-frame-pointer", *SANITIZER_FLAGS.get(sanitizer, [])]
    environment = dict(os.environ, MAJ_AUDIO_FFMPEG_DIR=str(host_ffmpeg_directory()))
    # Reports go to the standard error stream; without this the program would continue after the first undefined behavior.
    environment.setdefault("UBSAN_OPTIONS", "halt_on_error=1:print_stacktrace=1")

    with tempfile.TemporaryDirectory(prefix="majaudio-") as directory:
        work = Path(directory)
        objects, failures = compile_all(compiler, flags, sorted((HERE / "src").glob("*.cpp")), work / "src")
        test_flags = [*flags, "-I" + str(HERE / "tests"), "-I" + str(HERE / "tests/fake_ohaudio")]
        test_objects, test_failures = compile_all(compiler, test_flags, tests, work / "tests")
        # An archive links only what a test uses, so a test of one part does not depend on the state of the others.
        archive = work / "libMajAudioTest.a"
        if objects:
            run([shutil.which("ar") or fail("ar is not installed"), "rcs", archive, *objects.values()])

        def run_test(test):
            program = work / test.stem
            link = [compiler, *SANITIZER_FLAGS.get(sanitizer, []), test_objects[test], *([archive] if objects else []),
                    "-o", program, "-pthread"]
            if sys.platform != "darwin":
                link += ["-ldl", "-lm", "-rdynamic"]
            result = subprocess.run([str(part) for part in link], stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
            if result.returncode != 0:
                return test, False, 0.0, "linking failed\n" + result.stdout
            started = time.monotonic()
            try:
                result = subprocess.run([str(program)], cwd=directory, env=environment, stdout=subprocess.PIPE,
                                        stderr=subprocess.STDOUT, text=True, errors="replace", timeout=TEST_TIMEOUT_SECONDS)
                passed, output = result.returncode == 0, result.stdout
                if not passed:
                    output += f"exit code {result.returncode}\n"
            except subprocess.TimeoutExpired as error:
                passed, output = False, f"{error.stdout or ''}\nno result after {TEST_TIMEOUT_SECONDS} seconds\n"
            return test, passed, time.monotonic() - started, output

        failed = [source.stem for source in failures + test_failures]
        with concurrent.futures.ThreadPoolExecutor(os.cpu_count()) as pool:
            for test, passed, seconds, output in pool.map(run_test, test_objects):
                print(f"{'passed' if passed else 'FAILED'}  {test.stem}  ({seconds:.1f} s)")
                # A test that is named is being worked on, so its measurements matter even when it passes.
                if output and (names or not passed):
                    print("    " + output.rstrip().replace("\n", "\n    "))
                if not passed:
                    failed.append(test.stem)
    if failed:
        fail("failed: " + ", ".join(failed))


# --------------------------------------------------------------------------------------------------------- Host library

def build_host(output):
    compiler = host_compiler()
    with tempfile.TemporaryDirectory(prefix="majaudio-") as directory:
        objects, failures = compile_all(compiler, [*COMMON_FLAGS, *LIBRARY_FLAGS], sorted((HERE / "src").glob("*.cpp")),
                                        Path(directory))
        if failures:
            fail("the library does not compile")
        output.mkdir(parents=True, exist_ok=True)
        if sys.platform == "darwin":
            library = output / "libMajAudio.dylib"
            options = ["-dynamiclib", "-install_name", "@rpath/" + library.name]
        else:
            library = output / "libMajAudio.so"
            options = ["-shared", "-Wl,-soname," + library.name, "-Wl,--no-undefined", "-ldl", "-lm", "-pthread"]
        run([compiler, *objects.values(), "-o", library, *options])
    print(f"Built {library}")


# --------------------------------------------------------------------------------------------------- OpenHarmony library

def find_ndk(sdk):
    """Locates the native directory of an OpenHarmony SDK; accepts the SDK or its native directory."""
    named = sdk or os.environ.get("OHOS_NDK_HOME") or os.environ.get("OHOS_SDK")
    candidates = [Path(named).expanduser()] if named else [
        Path(root) / "DevEco-Studio.app/Contents/sdk/default/openharmony" for root in ("/Applications", Path.home() / "Applications")]
    for candidate in candidates:
        for directory in (candidate, candidate / "native"):
            if (directory / "oh-uni-package.json").is_file() and (directory / "sysroot/usr/include").is_dir():
                return directory.resolve()
    fail("no OpenHarmony NDK found; install DevEco Studio, pass --sdk or set OHOS_NDK_HOME")


class OhosTools:
    """The LLVM of the NDK, or the one in OHOS_LLVM_HOME for hosts that cannot run it, as in the FFmpeg build."""

    def __init__(self, ndk, work):
        self.ndk = ndk
        self.flags = ["--target=" + OHOS_TRIPLE, "--sysroot=" + str(ndk / "sysroot"), "-D__MUSL__"]
        self.cxx_flags = []
        foreign = os.environ.get("OHOS_LLVM_HOME")
        self.directory = Path(foreign).expanduser().absolute() / "bin" if foreign else ndk / "llvm/bin"
        self.compiler = self.tool("clang++")
        if foreign:
            self.flags += ["-resource-dir=" + str(self.pair_resources(work)), "-Wno-availability"]
            self.cxx_flags = ["-stdlib++-isystem", str(ndk / "llvm/include/libcxx-ohos/include/c++/v1")]
        if "#define __OHOS__ 1" not in run([self.compiler, "--target=" + OHOS_TRIPLE, "-dM", "-E", "-x", "c", os.devnull]):
            fail(f"{self.compiler} does not support OpenHarmony; use LLVM 17 or newer")

    def pair_resources(self, work):
        """Combines the builtin headers of the host's compiler with the compiler runtime of the NDK."""
        resources = work / "resources"
        shutil.copytree(Path(run([self.compiler, "-print-resource-dir"]).strip()) / "include", resources / "include")
        runtimes = sorted((self.ndk / "llvm/lib/clang").glob("*/lib/" + OHOS_TRIPLE))
        if not runtimes:
            fail(f"{self.ndk} has no compiler runtime for {OHOS_TRIPLE}")
        shutil.copytree(runtimes[-1], resources / "lib" / OHOS_TRIPLE, ignore=shutil.ignore_patterns("*san*", "*fuzzer*"))
        return resources

    def tool(self, name):
        path = self.directory / name
        if not path.is_file():
            fail(f"{path} does not exist; set OHOS_LLVM_HOME to an LLVM with bin/clang++, ld.lld, llvm-nm, llvm-readelf and llvm-strip")
        return path


def build_ohos(sdk, output):
    ndk = find_ndk(sdk)
    with tempfile.TemporaryDirectory(prefix="majaudio-") as directory:
        work = Path(directory)
        tools = OhosTools(ndk, work)
        flags = [*tools.flags, *tools.cxx_flags, *COMMON_FLAGS, *LIBRARY_FLAGS, "-ffunction-sections", "-fdata-sections",
                 # Source paths appear in assertions of the C++ library and must not depend on the checkout.
                 f"-ffile-prefix-map={REPOSITORY}=.", f"-ffile-prefix-map={ndk}=ndk"]
        objects, failures = compile_all(tools.compiler, flags, sorted((HERE / "src").glob("*.cpp")), work / "objects")
        if failures:
            fail("the library does not compile")
        library = work / OHOS_LIBRARY
        # Hidden visibility does not reach the startup objects of the NDK, which would export _init and _fini.
        exports = work / "exports.map"
        exports.write_text("{ global: " + " ".join(name + ";" for name in sorted(public_functions())) + " local: *; };\n")
        run([tools.compiler, *tools.flags, "-shared", "-fuse-ld=lld", "-nostdlib++", *objects.values(), "-o", library,
             "-Wl,-soname," + OHOS_LIBRARY, f"-Wl,--version-script={exports}", "-Wl,--no-undefined", "-Wl,--exclude-libs,ALL", "-Wl,--gc-sections", "-Wl,--as-needed",
             "-Wl,-Bsymbolic", "-Wl,-z,relro", "-Wl,-z,now", f"-Wl,-z,max-page-size={OHOS_PAGE_SIZE}", "-Wl,--build-id=sha1",
             "-L" + str(ndk / "llvm/lib" / OHOS_TRIPLE), "-l:libc++_static.a", "-l:libc++abi.a", "-l:libunwind.a",
             "-lohaudio", "-lqos", "-lhilog_ndk.z", "-lm"])
        run([tools.tool("llvm-strip"), "--strip-all", library])
        levels = verify_ohos(tools, library)
        output.mkdir(parents=True, exist_ok=True)
        installed = output / OHOS_LIBRARY
        shutil.copyfile(library, installed)
        installed.chmod(0o644)
    package = json.loads((ndk / "oh-uni-package.json").read_text(encoding="utf-8"))
    print(f"Built {installed} ({installed.stat().st_size} bytes) with {run([tools.compiler, '--version']).splitlines()[0]}"
          f" and NDK {package['version']}")
    print("Imported system functions and their API level: "
          + ", ".join(f"{name} {level}" for name, level in sorted(levels.items()) if level))
    print("Imported functions of the C library, for which the NDK states no level: "
          + ", ".join(sorted(name for name, level in levels.items() if not level)))


def public_functions():
    header = (HERE / "include/maj_audio.h").read_text(encoding="utf-8")
    return set(re.findall(r"^MAJ_AUDIO_API\s[^;(]*?\b(MajAudio_\w+)\(", header, re.MULTILINE))


def verify_ohos(tools, library):
    """Checks what a device's loader requires. Returns the imported functions with the API level that introduced them."""
    problems = []
    layout = run([tools.tool("llvm-readelf"), "--file-header", "--program-headers", "--dynamic", "--wide", library])
    if not re.search(r"Machine:\s+AArch64", layout) or not re.search(r"Type:\s+DYN", layout):
        problems.append("it is no AArch64 shared library")
    alignments = [int(line.split()[-1], 16) for line in layout.splitlines() if line.split()[:1] == ["LOAD"]]
    if not alignments or min(alignments) < OHOS_PAGE_SIZE:
        problems.append(f"its segments are not aligned to {OHOS_PAGE_SIZE} bytes")
    if re.findall(r"\(SONAME\).*\[(.*)\]", layout) != [OHOS_LIBRARY]:
        problems.append("its SONAME is not " + OHOS_LIBRARY)
    unexpected = set(re.findall(r"\(NEEDED\).*\[(.*)\]", layout)) - OHOS_SYSTEM_LIBRARIES
    if unexpected:
        problems.append("it needs other libraries: " + ", ".join(sorted(unexpected)))

    def symbols(option):
        listing = run([tools.tool("llvm-nm"), "--dynamic", option, "--format=posix", library])
        entries = [line.split() for line in listing.splitlines()]
        # Weak references, which the startup objects make to optional hooks, may stay unresolved.
        return {entry[0].split("@")[0] for entry in entries if entry[1] not in ("w", "v")}

    exported, imported, public = symbols("--defined-only"), symbols("--undefined-only"), public_functions()
    if exported != public:
        problems.append("its exports differ from maj_audio.h: missing " + (", ".join(sorted(public - exported)) or "none")
                        + "; unexpected " + (", ".join(sorted(exported - public)) or "none"))
    runtime = {name for name in imported if name.startswith(("_Z", "__cxa_", "__gxx_", "_Unwind_"))} - C_LIBRARY_RUNTIME_HOOKS
    if runtime:
        problems.append("it imports C++ runtime symbols: " + ", ".join(sorted(runtime)))

    levels = introduced_levels(tools.ndk / "sysroot/usr/include", imported - C_LIBRARY_RUNTIME_HOOKS)
    unknown = sorted(name for name, level in levels.items() if level is None)
    if unknown:
        problems.append("the NDK does not say since when these functions exist: " + ", ".join(unknown))
    newer = sorted(f"{name} (API {level})" for name, level in levels.items() if level and level > OHOS_MINIMUM_API)
    if newer:
        problems.append(f"it imports functions that API {OHOS_MINIMUM_API} lacks: " + ", ".join(newer))
    if problems:
        fail(f"{OHOS_LIBRARY} is not usable:\n  " + "\n  ".join(problems))
    return levels


def introduced_levels(headers, names):
    """Finds the API level of each function, zero for unannotated C library functions, or None where it is unknown."""
    levels = dict.fromkeys(names)
    for header in sorted(headers.rglob("*.h")):
        text = header.read_text(encoding="utf-8", errors="replace")
        for name in names:
            if name not in text:
                continue
            for match in re.finditer(rf"\b{name}\s*\(", text):
                is_in_comment = text.rfind("/*", 0, match.start()) > text.rfind("*/", 0, match.start())
                if is_in_comment:
                    continue
                level = declared_level(text, match.start())
                if level is not None:
                    levels[name] = level
                elif not name.startswith("OH_") and levels[name] is None:
                    levels[name] = 0
    return levels


def declared_level(text, position):
    """Returns the API level that the declaration around a position states, or None."""
    end = text.find(";", position)
    attribute = re.search(r"introduced\s*=\s*(\d+)", text[position:end])
    if attribute:
        return int(attribute[1])
    # Older functions state the level only in the comment before the declaration, unless it belongs to a macro in between.
    comment_end = text.rfind("*/", 0, position)
    if comment_end < 0 or re.search(r"[;{}#]", text[comment_end:position]):
        return None
    comment = text[text.rfind("/*", 0, comment_end):comment_end]
    since = re.search(r"@since\s+(\d+)", comment)
    return int(since[1]) if since else None


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--test", nargs="*", metavar="NAME", help="run all tests, or the named ones and show their output")
    action.add_argument("--host", type=Path, metavar="DIRECTORY", help="build the library of this computer into a directory")
    action.add_argument("--ohos", action="store_true", help="build and verify the OpenHarmony library")
    parser.add_argument("--sanitize", choices=sorted(SANITIZER_FLAGS), help="run the tests with a sanitizer")
    parser.add_argument("--sdk", help="the OpenHarmony SDK or its native directory (default: OHOS_NDK_HOME or DevEco Studio)")
    parser.add_argument("--output", type=Path, default=OHOS_OUTPUT, metavar="DIRECTORY",
                        help="where to put the OpenHarmony library (default: the plugin directory of the project)")
    arguments = parser.parse_args()
    if arguments.test is not None:
        run_tests(arguments.test, arguments.sanitize)
    elif arguments.host:
        build_host(arguments.host.resolve())
    else:
        build_ohos(arguments.sdk, arguments.output.resolve())


if __name__ == "__main__":
    main()
