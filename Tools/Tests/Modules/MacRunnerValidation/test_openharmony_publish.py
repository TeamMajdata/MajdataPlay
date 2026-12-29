"""Exercise the OpenHarmony prerelease against a simulated GitHub API and a synthetic package."""

from contextlib import ExitStack
import hashlib
import importlib.util
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[4]
SPEC = importlib.util.spec_from_file_location("publish_openharmony", ROOT / "Tools/CI/publish_openharmony.py")
PUBLISH = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PUBLISH)

SHA = "a" * 40
TAG = "openharmony-nightly"
FILENAME = "MajdataPlay-OpenHarmony-arm64-nightly.hap"
DATA = b"new test package"
DIGEST = hashlib.sha256(DATA).hexdigest()


class OpenHarmonyPublishTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        self.hap = Path(stack.enter_context(tempfile.TemporaryDirectory())) / "MajdataPlay.hap"
        self.hap.write_bytes(DATA)
        self.head = SHA
        self.tag = "b" * 40
        self.assets = {1: {"id": 1, "name": FILENAME}}
        self.body = "previous notes"
        self.reject_tag = False
        stack.enter_context(patch.dict(os.environ, GITHUB_SHA=SHA, GITHUB_RUN_ID="42", GITHUB_RUN_ATTEMPT="3"))
        self.api = stack.enter_context(patch.object(PUBLISH, "api", side_effect=self.request))
        self.command = stack.enter_context(patch.object(subprocess, "run", side_effect=self.upload))

    def request(self, path, method="GET", optional=False, **fields):
        """Accept only the dedicated branch, tag, release and its assets."""
        if path == "git/ref/heads/platform/OpenHarmony" and method == "GET":
            return {"object": {"sha": self.head}}
        if path == f"git/ref/tags/{TAG}" and method == "GET":
            return {"object": {"sha": self.tag}} if self.tag else None
        if path == "git/refs" and method == "POST":
            self.assertEqual(fields["ref"], f"refs/tags/{TAG}")
            self.tag = fields["sha"]
        elif path == f"git/refs/tags/{TAG}" and method == "PATCH":
            self.assertIs(fields["force"], False)
            if self.reject_tag:
                raise RuntimeError("tag rejected")
            self.tag = fields["sha"]
        elif path in (f"releases/tags/{TAG}", "releases/8") and method == "GET":
            if self.tag:
                return {"id": 8, "prerelease": True, "draft": False, "immutable": False,
                        "assets": list(self.assets.values()), "body": self.body}
        elif path == "releases/8" and method == "PATCH":
            self.body = fields["body"]
        elif path in ("releases/assets/1", "releases/assets/2"):
            key = int(path[-1])
            if method == "DELETE":
                del self.assets[key]
            else:
                self.assertEqual(method, "PATCH")
                self.assertNotIn(fields["name"], [a["name"] for a in self.assets.values()])
                self.assets[key]["name"] = fields["name"]
        else:
            self.fail(f"Unexpected {method} {path}")

    def upload(self, command, **kwargs):
        self.assertEqual(command[:4], ["gh", "release", "upload", TAG])
        self.assertNotIn("--clobber", command)
        staged = Path(command[4])
        self.assertEqual(staged.read_bytes(), DATA)
        self.assets[2] = {"id": 2, "name": staged.name, "size": len(DATA),
                          "state": "uploaded", "digest": f"sha256:{DIGEST}"}

    def test_first_prerelease_includes_package_and_corresponding_source(self):
        self.tag = None
        self.command.side_effect = None
        PUBLISH.publish(self.hap)
        self.assertEqual(self.tag, SHA)
        command = self.command.call_args.args[0]
        self.assertEqual(command[:5], ["gh", "release", "create", TAG, str(self.hap.with_name(FILENAME))])
        self.assertEqual(self.hap.with_name(FILENAME).read_bytes(), DATA)
        for flag in ("--verify-tag", "--prerelease", "--latest=false"):
            self.assertIn(flag, command)
        notes = self.command.call_args.kwargs["input"]
        for text in (f"/tree/{SHA}", f"/blob/{SHA}/LICENSE", "All Rights Reserved", DIGEST):
            self.assertIn(text, notes)

    def test_stale_run_does_not_publish(self):
        self.head = "c" * 40
        PUBLISH.publish(self.hap)
        self.command.assert_not_called()
        self.api.assert_called_once_with("git/ref/heads/platform/OpenHarmony")

    def test_successful_replacement_preserves_the_download_name(self):
        PUBLISH.publish(self.hap)
        self.assertEqual(self.tag, SHA)
        self.assertEqual(list(self.assets), [2])
        self.assertEqual(self.assets[2]["name"], FILENAME)
        self.assertIn(DIGEST, self.body)

    def assert_previous_release(self):
        self.assertEqual(self.tag, "b" * 40)
        self.assertEqual(self.body, "previous notes")
        self.assertEqual(self.assets, {1: {"id": 1, "name": FILENAME}})

    def test_push_during_upload_discards_staging_asset(self):
        def advance_branch(*args, **kwargs):
            self.upload(*args, **kwargs)
            self.head = "c" * 40

        self.command.side_effect = advance_branch
        PUBLISH.publish(self.hap)
        self.assert_previous_release()

    def test_mismatched_digest_discards_only_the_staging_asset(self):
        def corrupt_upload(*args, **kwargs):
            self.upload(*args, **kwargs)
            self.assets[2]["digest"] = "sha256:" + "0" * 64

        self.command.side_effect = corrupt_upload
        with self.assertRaisesRegex(RuntimeError, "digest mismatch"):
            PUBLISH.publish(self.hap)
        self.assert_previous_release()

    def test_failed_upload_keeps_previous_release(self):
        self.command.side_effect = subprocess.CalledProcessError(1, "gh")
        with self.assertRaises(subprocess.CalledProcessError):
            PUBLISH.publish(self.hap)
        self.assert_previous_release()

    def test_failed_tag_update_restores_previous_release(self):
        self.reject_tag = True
        with self.assertRaisesRegex(RuntimeError, "tag rejected"):
            PUBLISH.publish(self.hap)
        self.assert_previous_release()


if __name__ == "__main__":
    unittest.main()
