"""Publish a verified ARM64 HAP to the dedicated OpenHarmony prerelease."""

import argparse
from contextlib import ExitStack
from datetime import date
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
from zipfile import ZIP_DEFLATED, ZipFile

REPO = "TeamMajdata/MajdataPlay"
BRANCH = "platform/OpenHarmony"
TAG = "openharmony-nightly"
TITLE = "OpenHarmony Nightly"
LEGACY_HAP = "MajdataPlay-OpenHarmony-arm64-nightly.hap"
NIGHTLY_ZIP = re.compile(r"MajdataPlay-OpenHarmony-[A-Za-z0-9._+-]+-[0-9]{8}-(?P<sha>[0-9a-f]{7})-nightly\.arm64-v8a\.zip")


def package(hap, settings, output, sha, day):
    """Use the Android nightly naming convention and the Mac runner's build date."""
    text = settings.read_text(encoding="utf-8-sig")
    version = re.search(r"^  bundleVersion: +([^\s]+)", text, re.MULTILINE)
    if not version:
        raise ValueError("Missing bundleVersion in ProjectSettings.asset")
    name = f"MajdataPlay-OpenHarmony-{version[1]}-{day:%Y%m%d}-{sha[:7]}-nightly.arm64-v8a.zip"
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


def api(path, method="GET", optional=False, **fields):
    """Call the GitHub REST API, distinguishing a missing tag or release from a failed request."""
    command = ["gh", "api", f"repos/{REPO}/{path}", "--method", method]
    if fields:
        command.extend(["--input", "-"])
    result = subprocess.run(command, input=json.dumps(fields) if fields else None,
                            capture_output=True, text=True)
    if result.returncode:
        if optional and "(HTTP 404)" in result.stderr:
            return None
        raise RuntimeError(f"{method} {path} failed: {result.stderr.strip()}")
    return json.loads(result.stdout) if result.stdout else None


def current(sha):
    """A slow job or a rerun of an older push must not roll the nightly back."""
    if api(f"git/ref/heads/{BRANCH}")["object"]["sha"] == sha:
        return True
    print(f"Skipping publication because {BRANCH} has advanced beyond {sha}.")
    return False


def advance_tag(tag, sha):
    """Create the dedicated lightweight tag, or advance it by fast-forward only."""
    ref = f"refs/tags/{TAG}"
    if tag is None:
        api("git/refs", "POST", ref=ref, sha=sha)
    elif tag["object"]["sha"] != sha:
        api(f"git/{ref}", "PATCH", sha=sha, force=False)


def replace_asset(release, tag, sha, archive, digest):
    """Keep the previous nightly available until the new package and tag are ready."""
    release_path = f"releases/{release['id']}"
    previous = [asset for asset in release["assets"]
                if asset["name"] == LEGACY_HAP or NIGHTLY_ZIP.fullmatch(asset["name"])]
    name = archive.name
    staged = archive.with_name(f"openharmony-{os.environ['GITHUB_RUN_ID']}-{os.environ['GITHUB_RUN_ATTEMPT']}.zip")
    archive.rename(staged)
    subprocess.run(["gh", "release", "upload", TAG, str(staged), "--repo", REPO], check=True)
    uploaded = next(asset for asset in api(release_path)["assets"] if asset["name"] == staged.name)
    asset_path = f"releases/assets/{uploaded['id']}"
    with ExitStack() as rollback:
        rollback.callback(api, asset_path, "DELETE")
        if uploaded["state"] != "uploaded" or uploaded["size"] != staged.stat().st_size:
            raise RuntimeError("Incomplete OpenHarmony release asset")
        if uploaded.get("digest") != f"sha256:{digest}":
            raise RuntimeError("OpenHarmony release asset digest mismatch")
        if not current(sha):
            return
        # Only a rerun of the same build can collide with the new filename.
        for asset in previous:
            if asset["name"] == name:
                old_path = f"releases/assets/{asset['id']}"
                api(old_path, "PATCH", name=f"{name}.{asset['id']}.previous")
                rollback.callback(api, old_path, "PATCH", name=name)

        api(asset_path, "PATCH", name=name)
        rollback.callback(api, asset_path, "PATCH", name=staged.name)
        api(release_path, "PATCH", body=release_notes(sha, name, digest), prerelease=True, make_latest="false")
        rollback.callback(api, release_path, "PATCH", body=release["body"])
        advance_tag(tag, sha)
        rollback.pop_all()

    for asset in previous:
        api(f"releases/assets/{asset['id']}", "DELETE")


def release_notes(sha, name, digest):
    """Include the checksum of the ZIP in the public notes."""
    return notes(sha) + f"\nSHA-256 of `{name}`\n\n`{digest}`\n"


def publish(archive):
    """Create the first release with its asset or update the existing prerelease in place."""
    sha = os.environ["GITHUB_SHA"]
    if not current(sha):
        return
    match = NIGHTLY_ZIP.fullmatch(archive.name)
    if not match or match["sha"] != sha[:7]:
        raise ValueError("Expected the OpenHarmony ZIP for the current commit")
    checksum = hashlib.sha256()
    with archive.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(block)
    digest = checksum.hexdigest()
    tag = api(f"git/ref/tags/{TAG}", optional=True)
    release = api(f"releases/tags/{TAG}", optional=True)
    if release is None:
        advance_tag(tag, sha)
        subprocess.run(["gh", "release", "create", TAG, str(archive), "--repo", REPO,
                        "--verify-tag", "--prerelease", "--latest=false", "--title", TITLE,
                        "--notes-file", "-"], input=release_notes(sha, archive.name, digest), text=True, check=True)
    else:
        if not release["prerelease"] or release["draft"] or release["immutable"]:
            raise RuntimeError(f"Refusing to replace a non-nightly release at {TAG}")
        replace_asset(release, tag, sha, archive, digest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--notes", action="store_true")
    action.add_argument("--package", type=Path, metavar="HAP")
    action.add_argument("archive", type=Path, nargs="?")
    args = parser.parse_args()
    if args.notes:
        print(notes(os.environ["GITHUB_SHA"]))
    elif args.package:
        name = package(args.package, Path("ProjectSettings/ProjectSettings.asset"),
                       Path(os.environ["RUNNER_TEMP"]), os.environ["GITHUB_SHA"], date.today())
        print(f"name={name}")
    else:
        publish(args.archive)
