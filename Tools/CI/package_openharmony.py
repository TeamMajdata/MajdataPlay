"""Package the OpenHarmony HAP and verify the download for the shared Nightly."""

import argparse
from datetime import date
import hashlib
import os
from pathlib import Path
import re
from zipfile import ZIP_DEFLATED, ZipFile

from verify_openharmony_hap import verify_archive

REPO = "TeamMajdata/MajdataPlay"
NIGHTLY_ZIP = re.compile(
    r"MajdataPlay-OpenHarmony-(?P<version>[A-Za-z0-9._+-]+)-[0-9]{8}-(?P<sha>[0-9a-f]{7})-nightly\.arm64-v8a\.zip"
)


def bundle_version(settings):
    """Read the same project version as the Android build."""
    text = settings.read_text(encoding="utf-8-sig")
    version = re.search(r"^  bundleVersion: +([^\s]+)", text, re.MULTILINE)
    if not version:
        raise ValueError("Missing bundleVersion in ProjectSettings.asset")
    return version[1]


def package(hap, settings, output, sha, day):
    """Use the Android nightly naming convention and the Mac runner's build date."""
    version = bundle_version(settings)
    name = f"MajdataPlay-OpenHarmony-{version}-{day:%Y%m%d}-{sha[:7]}-nightly.arm64-v8a.zip"
    if not NIGHTLY_ZIP.fullmatch(name):
        raise ValueError("Invalid OpenHarmony build version or revision")
    path = output / name
    with ZipFile(path, "w", compression=ZIP_DEFLATED) as archive:
        archive.write(hap, arcname=path.with_suffix(".hap").name)
    return name


def notes(sha):
    """Link each download to its exact source, including the pinned submodules."""
    root = f"https://github.com/{REPO}"
    return f"""**OpenHarmony · ARM64 · API 13+**

Extract the HAP from the ZIP before installing it.
This test build uses Tuanjie's development signature. Some devices may refuse installation.
See the [build and signing guide]({root}/blob/{sha}/Tools/Tuanjie/README.md#signing).

[Corresponding source at `{sha[:9]}`]({root}/tree/{sha}) · [GPLv3]({root}/blob/{sha}/LICENSE) · [Asset rights]({root}/blob/{sha}/README.md#license-and-asset-rights)

For the full source, check out `{sha}` with Git LFS installed and run
`git submodule update --init --recursive`. Third-party components retain their own licenses.
The xxlb character and voice are All Rights Reserved.
"""


def release_notes(directory, settings, sha):
    """Validate everything the shared publisher will upload from this artifact."""
    entries = list(directory.iterdir())
    if len(entries) != 1 or not entries[0].is_file() or entries[0].is_symlink():
        raise ValueError("Expected one OpenHarmony release ZIP")
    archive = entries[0]
    match = NIGHTLY_ZIP.fullmatch(archive.name)
    if not match or match["sha"] != sha[:7] or match["version"] != bundle_version(settings):
        raise ValueError("Expected the OpenHarmony ZIP for this version and commit")
    verify_archive(archive)
    checksum = hashlib.sha256()
    with archive.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(block)
    return "\n" + notes(sha) + f"\nSHA-256 of `{archive.name}`\n\n`{checksum.hexdigest()}`\n"


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--package", type=Path, metavar="HAP")
    action.add_argument("--release-notes", type=Path, metavar="ARTIFACT_DIRECTORY")
    args = parser.parse_args()
    sha = os.environ["GITHUB_SHA"]
    settings = Path("ProjectSettings/ProjectSettings.asset")
    if args.package:
        name = package(args.package, settings, Path(os.environ["RUNNER_TEMP"]), sha, date.today())
        print(f"name={name}")
        if os.environ.get("GITHUB_STEP_SUMMARY"):
            with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
                print(notes(sha), file=summary)
    else:
        print(release_notes(args.release_notes, settings, sha))
