#!/usr/bin/env python3
"""Copies the project to a directory of its own and converts the copy for the Tuanjie editor.

Usage: prepare_project.py OUTPUT_DIRECTORY
Run it again to update an existing copy; the Library of the copy is kept. Works on Windows, macOS and Linux.
"""

import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

MARKER = ".tuanjie-copy"
TOOLS = Path(__file__).resolve().parent
SOURCE = TOOLS.parent.parent
PROJECT_DIRECTORIES = ["Assets", "Packages", "ProjectSettings", "ThirdParty"]
IGNORED_NAMES = {".git", ".github", ".DS_Store"}
# The lock file belongs to the other manifest; the one that Tuanjie writes stays in the copy.
KEPT_FILES = {"Packages": {"packages-lock.json"}}
SQLITE_LIBRARY = "Assets/Plugins/OpenHarmony/SQLite/arm64-v8a/libgilzoide-sqlite-net.so"
# File systems store different fractions of a second; NTFS counts in steps of 100 ns.
TIME_TOLERANCE_NS = 1000


def fail(message):
    sys.exit(f"prepare_project: {message}")


def check_output(output):
    """Stops when the directory cannot hold a copy, or holds something else."""
    if not output.parent.is_dir():
        fail(f"{output.parent} does not exist")
    # The OpenHarmony build tools reject every other character, and a path that ends in a period.
    path = output.as_posix()[len(output.drive):]
    if not re.fullmatch(r"[A-Za-z0-9._/-]+", path) or path.endswith("."):
        fail(f"the path may contain only letters, digits, '.', '_' and '-', and may not end in a period: {output}")
    if output == SOURCE or SOURCE in output.parents:
        fail(f"the copy must be outside the repository: {output}")
    if output in SOURCE.parents:
        fail(f"the copy must not contain the repository: {output}")
    # Files that are not in the repository are deleted from the copy, so never touch a directory of someone else.
    if output.exists() and not (output / MARKER).is_file():
        if not output.is_dir() or any(output.iterdir()):
            fail(f"{output} exists and is not a copy made by this script")
    if is_open_in_editor(output / "Temp" / "UnityLockfile"):
        fail(f"{output} is open in an editor; close it first")


def is_open_in_editor(lock):
    """Gets whether a running editor holds the lock file; a crashed one leaves the file behind."""
    if not lock.exists():
        return False
    if os.name == "nt":
        try:
            with open(lock, "r+b"):
                return False
        except PermissionError:
            return True
    if shutil.which("lsof") is None:
        return False
    return subprocess.run(["lsof", str(lock)], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL).returncode == 0


def check_submodules():
    command = ["git", "config", "-f", str(SOURCE / ".gitmodules"), "--get-regexp", r"^submodule\..*\.path$"]
    for line in subprocess.run(command, check=True, stdout=subprocess.PIPE).stdout.decode().splitlines():
        path = line.split(" ", 1)[1]
        if not (SOURCE / path / ".git").exists():
            fail(f"submodule {path} is missing; run: git submodule update --init --recursive")


def clone_files(output):
    """Shares the file blocks with the repository where the system can; the mirror completes a failed clone."""
    options = {"darwin": ["-cRp"], "linux": ["-Rp", "--reflink=auto"]}.get(sys.platform)
    if options is None:
        return
    for name in PROJECT_DIRECTORIES:
        subprocess.run(["cp", *options, str(SOURCE / name), str(output)], stderr=subprocess.DEVNULL)


def remove(entry):
    if entry.is_dir(follow_symlinks=False):
        shutil.rmtree(entry.path, onerror=remove_read_only)
    else:
        try:
            os.unlink(entry.path)
        except PermissionError:
            remove_read_only(os.unlink, entry.path, None)


def remove_read_only(function, path, _):
    """Retries a deletion that Windows refuses for read-only files, such as those of a Git directory."""
    os.chmod(path, 0o700)
    function(path)


def is_same_file(source, target):
    """Compares size and time. The converter changes the time of its files, so they are copied and converted again."""
    source_stat = source.stat(follow_symlinks=False)
    target_stat = target.stat(follow_symlinks=False)
    return (source_stat.st_size == target_stat.st_size
            and abs(source_stat.st_mtime_ns - target_stat.st_mtime_ns) <= TIME_TOLERANCE_NS)


def mirror(source, target, kept=frozenset()):
    """Makes a directory equal to its source, except for ignored names in the source and kept files in the target."""
    os.makedirs(target, exist_ok=True)
    with os.scandir(source) as entries:
        wanted = {entry.name: entry for entry in entries if entry.name not in IGNORED_NAMES and entry.name not in kept}
    with os.scandir(target) as entries:
        existing = {entry.name: entry for entry in entries}
    for name, entry in existing.items():
        if name in kept:
            continue
        is_replaced = name in wanted and (entry.is_dir(follow_symlinks=False) != wanted[name].is_dir(follow_symlinks=False))
        if name not in wanted or is_replaced:
            remove(entry)
    for name, entry in wanted.items():
        path = os.path.join(target, name)
        if entry.is_dir(follow_symlinks=False):
            mirror(entry.path, path)
        elif name not in existing or existing[name].is_dir(follow_symlinks=False) or not is_same_file(entry, existing[name]):
            if os.path.lexists(path):
                os.chmod(path, 0o600)
                os.unlink(path)
            shutil.copy2(entry.path, path, follow_symlinks=False)


def main():
    if len(sys.argv) != 2 or not sys.argv[1]:
        fail("usage: prepare_project.py OUTPUT_DIRECTORY")
    output = Path(sys.argv[1]).expanduser().resolve()
    check_output(output)
    check_submodules()

    if not (output / MARKER).is_file():
        print(f"Creating {output}", flush=True)
        output.mkdir(exist_ok=True)
        (output / MARKER).touch()
        clone_files(output)
    else:
        print(f"Updating {output}", flush=True)
    for name in PROJECT_DIRECTORIES:
        # A new copy has no lock file of its own yet, so nothing from the clone is kept.
        kept = KEPT_FILES.get(name, frozenset()) if (output / "Library").is_dir() else frozenset()
        mirror(SOURCE / name, output / name, kept)
    if not (output / "Library").is_dir():
        (output / "Packages" / "packages-lock.json").unlink(missing_ok=True)

    print("Converting the copy to Tuanjie", flush=True)
    converter = [sys.executable, "-I", str(TOOLS / "convert_project.py"), str(output)]
    if subprocess.run(converter).returncode != 0:
        fail("the conversion failed")
    if not (output / SQLITE_LIBRARY).is_file():
        print("warning: the SQLite library for OpenHarmony is missing, so the game cannot open its databases; "
              "run Tools/Tuanjie/build_sqlite.sh, then this script again", file=sys.stderr)
    print(f"Prepared {output}")


if __name__ == "__main__":
    main()
