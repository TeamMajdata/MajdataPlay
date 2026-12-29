"""Publish a verified ARM64 HAP to the dedicated OpenHarmony prerelease."""

import argparse
from contextlib import ExitStack
import hashlib
import json
import os
from pathlib import Path
import subprocess

REPO = "TeamMajdata/MajdataPlay"
BRANCH = "platform/OpenHarmony"
TAG = "openharmony-nightly"
TITLE = "OpenHarmony Nightly"
FILENAME = "MajdataPlay-OpenHarmony-arm64-nightly.hap"


def notes(sha):
    """Link each download to its exact source, including the pinned submodules."""
    root = f"https://github.com/{REPO}"
    return f"""**OpenHarmony · ARM64 · API 13+**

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


def replace_asset(release, tag, sha, hap, digest):
    """Upload first, then swap names so a failed upload leaves the old download intact."""
    release_path = f"releases/{release['id']}"
    previous = next((asset for asset in release["assets"] if asset["name"] == FILENAME), None)
    staged = hap.with_name(f"openharmony-{os.environ['GITHUB_RUN_ID']}-{os.environ['GITHUB_RUN_ATTEMPT']}.hap")
    hap.rename(staged)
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
        if previous:
            old_path = f"releases/assets/{previous['id']}"
            api(old_path, "PATCH", name=f"{FILENAME}.{previous['id']}.previous")
            rollback.callback(api, old_path, "PATCH", name=FILENAME)

        api(asset_path, "PATCH", name=FILENAME)
        rollback.callback(api, asset_path, "PATCH", name=staged.name)
        api(release_path, "PATCH", body=release_notes(sha, digest), prerelease=True, make_latest="false")
        rollback.callback(api, release_path, "PATCH", body=release["body"])
        advance_tag(tag, sha)
        rollback.pop_all()

    if previous:
        api(old_path, "DELETE")


def release_notes(sha, digest):
    """Include the checksum of the HAP in the public notes."""
    return notes(sha) + f"\nSHA-256 of `{FILENAME}`\n\n`{digest}`\n"


def publish(hap):
    """Create the first release with its asset or update the existing prerelease in place."""
    sha = os.environ["GITHUB_SHA"]
    if not current(sha):
        return
    checksum = hashlib.sha256()
    with hap.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            checksum.update(block)
    digest = checksum.hexdigest()
    tag = api(f"git/ref/tags/{TAG}", optional=True)
    release = api(f"releases/tags/{TAG}", optional=True)
    if release is None:
        advance_tag(tag, sha)
        package = hap.with_name(FILENAME)
        hap.rename(package)
        subprocess.run(["gh", "release", "create", TAG, str(package), "--repo", REPO,
                        "--verify-tag", "--prerelease", "--latest=false", "--title", TITLE,
                        "--notes-file", "-"], input=release_notes(sha, digest), text=True, check=True)
    else:
        if not release["prerelease"] or release["draft"] or release["immutable"]:
            raise RuntimeError(f"Refusing to replace a non-nightly release at {TAG}")
        replace_asset(release, tag, sha, hap, digest)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    action = parser.add_mutually_exclusive_group(required=True)
    action.add_argument("--notes", action="store_true")
    action.add_argument("hap", type=Path, nargs="?")
    args = parser.parse_args()
    if args.notes:
        print(notes(os.environ["GITHUB_SHA"]))
    else:
        publish(args.hap)
