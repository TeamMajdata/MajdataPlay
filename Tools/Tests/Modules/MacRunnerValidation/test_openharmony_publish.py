"""Exercise the OpenHarmony prerelease against a simulated GitHub API and a synthetic package."""

from contextlib import ExitStack
from datetime import date
import hashlib
import importlib.util
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile

from test_openharmony_hap import HAP, archive


ROOT = Path(__file__).resolve().parents[4]
SPEC = importlib.util.spec_from_file_location("publish_openharmony", ROOT / "Tools/CI/publish_openharmony.py")
PUBLISH = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(PUBLISH)

SHA = "a" * 40
TAG = "openharmony-nightly"
FILENAME = "MajdataPlay-OpenHarmony-2.1.5-20261224-aaaaaaa-nightly.arm64-v8a.zip"
DATA = b"new test package"
DIGEST = hashlib.sha256(DATA).hexdigest()


class OpenHarmonyPackageTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.directory = Path(temporary.name)
        self.hap = self.directory / "MajdataPlay.hap"
        self.hap.write_bytes(archive().getvalue())
        self.settings = self.directory / "ProjectSettings.asset"
        self.settings.write_text("PlayerSettings:\n  tvOSBundleVersion: 1.0\n  bundleVersion: 2.1.5\n")

    def test_android_style_name_and_signed_package_round_trip(self):
        name = PUBLISH.package(self.hap, self.settings, self.directory, SHA, date(2026, 12, 24))
        self.assertEqual(name, FILENAME)
        path = self.directory / name
        HAP.verify_archive(path)
        with ZipFile(path) as outer:
            member = path.with_suffix(".hap").name
            self.assertEqual(outer.namelist(), [member])
            self.assertEqual(outer.getinfo(member).compress_type, ZIP_DEFLATED)
            self.assertEqual(outer.read(member), self.hap.read_bytes())

    def test_missing_or_unsafe_version_is_rejected(self):
        for text in ("", "  bundleVersion: ../../other"):
            self.settings.write_text(text)
            with self.subTest(text=text), self.assertRaises(ValueError):
                PUBLISH.package(self.hap, self.settings, self.directory, SHA, date(2026, 12, 24))

    def test_rejects_uncompressed_misnamed_extra_or_invalid_contents(self):
        path = self.directory / FILENAME
        for case in ("stored", "misnamed", "extra", "invalid"):
            with self.subTest(case=case):
                method = ZIP_STORED if case == "stored" else ZIP_DEFLATED
                with ZipFile(path, "w", method) as outer:
                    name = "other.hap" if case == "misnamed" else path.with_suffix(".hap").name
                    data = archive(omit="libSkiaSharp.so").getvalue() if case == "invalid" else self.hap.read_bytes()
                    outer.writestr(name, data)
                    if case == "extra":
                        outer.writestr("editor.log", b"private")
                with self.assertRaises(ValueError):
                    HAP.verify_archive(path)


class OpenHarmonyPublishTests(unittest.TestCase):
    def setUp(self):
        stack = ExitStack()
        self.addCleanup(stack.close)
        self.archive = Path(stack.enter_context(tempfile.TemporaryDirectory())) / FILENAME
        self.archive.write_bytes(DATA)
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
        elif path in ("releases/assets/1", "releases/assets/2", "releases/assets/3"):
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
        PUBLISH.publish(self.archive)
        self.assertEqual(self.tag, SHA)
        command = self.command.call_args.args[0]
        self.assertEqual(command[:5], ["gh", "release", "create", TAG, str(self.archive)])
        self.assertEqual(self.archive.read_bytes(), DATA)
        for flag in ("--verify-tag", "--prerelease", "--latest=false"):
            self.assertIn(flag, command)
        notes = self.command.call_args.kwargs["input"]
        for text in (f"/tree/{SHA}", f"/blob/{SHA}/LICENSE", "All Rights Reserved", DIGEST):
            self.assertIn(text, notes)

    def test_stale_run_does_not_publish(self):
        self.head = "c" * 40
        PUBLISH.publish(self.archive)
        self.command.assert_not_called()
        self.api.assert_called_once_with("git/ref/heads/platform/OpenHarmony")

    def test_same_day_rerun_replaces_same_filename(self):
        PUBLISH.publish(self.archive)
        self.assertEqual(self.tag, SHA)
        self.assertEqual(list(self.assets), [2])
        self.assertEqual(self.assets[2]["name"], FILENAME)
        self.assertIn(DIGEST, self.body)

    def test_replaces_legacy_and_earlier_packages_only(self):
        self.assets[1]["name"] = "MajdataPlay-OpenHarmony-arm64-nightly.hap"
        self.assets[3] = {"id": 3, "name": FILENAME.replace("aaaaaaa", "bbbbbbb")}
        self.assets[4] = {"id": 4, "name": "unrelated.zip"}
        PUBLISH.publish(self.archive)
        self.assertEqual(self.tag, SHA)
        self.assertEqual({asset["name"] for asset in self.assets.values()}, {FILENAME, "unrelated.zip"})
        self.assertIn(FILENAME, self.body)

    def test_wrong_commit_filename_is_rejected_before_upload(self):
        with self.assertRaisesRegex(ValueError, "current commit"):
            PUBLISH.publish(self.archive.with_name(FILENAME.replace("aaaaaaa", "bbbbbbb")))
        self.command.assert_not_called()
        self.assert_previous_release()

    def assert_previous_release(self):
        self.assertEqual(self.tag, "b" * 40)
        self.assertEqual(self.body, "previous notes")
        self.assertEqual(self.assets, {1: {"id": 1, "name": FILENAME}})

    def test_push_during_upload_discards_staging_asset(self):
        def advance_branch(*args, **kwargs):
            self.upload(*args, **kwargs)
            self.head = "c" * 40

        self.command.side_effect = advance_branch
        PUBLISH.publish(self.archive)
        self.assert_previous_release()

    def test_mismatched_digest_discards_only_the_staging_asset(self):
        def corrupt_upload(*args, **kwargs):
            self.upload(*args, **kwargs)
            self.assets[2]["digest"] = "sha256:" + "0" * 64

        self.command.side_effect = corrupt_upload
        with self.assertRaisesRegex(RuntimeError, "digest mismatch"):
            PUBLISH.publish(self.archive)
        self.assert_previous_release()

    def test_failed_upload_keeps_previous_release(self):
        self.command.side_effect = subprocess.CalledProcessError(1, "gh")
        with self.assertRaises(subprocess.CalledProcessError):
            PUBLISH.publish(self.archive)
        self.assert_previous_release()

    def test_failed_tag_update_restores_previous_release(self):
        self.reject_tag = True
        with self.assertRaisesRegex(RuntimeError, "tag rejected"):
            PUBLISH.publish(self.archive)
        self.assert_previous_release()


if __name__ == "__main__":
    unittest.main()
