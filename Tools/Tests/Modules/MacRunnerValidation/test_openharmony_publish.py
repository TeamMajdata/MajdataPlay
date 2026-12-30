"""Check the OpenHarmony ZIP and shared Nightly preflight without any GitHub requests."""

from datetime import date
import hashlib
import importlib.util
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZIP_DEFLATED, ZIP_STORED, ZipFile

from test_openharmony_hap import HAP, archive


ROOT = Path(__file__).resolve().parents[4]
SCRIPT = ROOT / "Tools/CI/package_openharmony.py"
SPEC = importlib.util.spec_from_file_location("package_openharmony", SCRIPT)
PACKAGE = importlib.util.module_from_spec(SPEC)
with patch.dict(sys.modules, verify_openharmony_hap=HAP):
    SPEC.loader.exec_module(PACKAGE)

SHA = "a" * 40
FILENAME = "MajdataPlay-OpenHarmony-2.1.5-20261224-aaaaaaa-nightly.arm64-v8a.zip"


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
        name = PACKAGE.package(self.hap, self.settings, self.directory, SHA, date(2026, 12, 24))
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
                PACKAGE.package(self.hap, self.settings, self.directory, SHA, date(2026, 12, 24))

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

    def test_shared_nightly_keeps_the_release_zip_and_includes_its_source_and_checksum(self):
        project = self.directory / "ProjectSettings"
        project.mkdir()
        self.settings.rename(project / "ProjectSettings.asset")
        runner = self.directory / "runner temp"
        runner.mkdir()
        summary = self.directory / "summary.md"
        env = dict(os.environ, GITHUB_SHA=SHA, RUNNER_TEMP=str(runner), GITHUB_STEP_SUMMARY=str(summary))
        cmd = [sys.executable, "-B", str(SCRIPT)]
        result = subprocess.run(cmd + ["--package", str(self.hap)], cwd=self.directory, env=env,
                                check=True, capture_output=True, text=True)
        key, name = result.stdout.strip().split("=", 1)
        self.assertEqual(key, "name")
        self.assertIn(SHA, summary.read_text())

        # upload-artifact wraps the single ZIP with compression-level 0.
        artifact = self.directory / "out-OpenHarmony.zip"
        downloaded = self.directory / "collected/out-OpenHarmony"
        with ZipFile(artifact, "w", ZIP_STORED) as outer:
            outer.write(runner / name, arcname=name)
        with ZipFile(artifact) as outer:
            outer.extractall(downloaded)
        result = subprocess.run(cmd + ["--release-notes", str(downloaded)], cwd=self.directory,
                                env=env, check=True, capture_output=True, text=True)
        notes = result.stdout
        self.assertIn(name, notes)
        self.assertIn(hashlib.sha256((runner / name).read_bytes()).hexdigest(), notes)
        self.assertIn(f"/tree/{SHA}", notes)
        self.assertIn(f"/blob/{SHA}/LICENSE", notes)
        self.assertIn("development signature", notes)
        self.assertIn("All Rights Reserved", notes)

    def test_preflight_rejects_missing_extra_or_unpacked_files(self):
        downloaded = self.directory / "out-OpenHarmony"
        downloaded.mkdir()
        with self.assertRaisesRegex(ValueError, "one OpenHarmony"):
            PACKAGE.release_notes(downloaded, self.settings, SHA)
        (downloaded / "MajdataPlay.hap").write_bytes(self.hap.read_bytes())
        with self.assertRaisesRegex(ValueError, "version and commit"):
            PACKAGE.release_notes(downloaded, self.settings, SHA)
        PACKAGE.package(self.hap, self.settings, downloaded, SHA, date(2026, 12, 24))
        with self.assertRaisesRegex(ValueError, "one OpenHarmony"):
            PACKAGE.release_notes(downloaded, self.settings, SHA)

    def test_preflight_rejects_a_different_commit_or_project_version(self):
        downloaded = self.directory / "out-OpenHarmony"
        downloaded.mkdir()
        PACKAGE.package(self.hap, self.settings, downloaded, SHA, date(2026, 12, 24))
        with self.assertRaisesRegex(ValueError, "version and commit"):
            PACKAGE.release_notes(downloaded, self.settings, "b" * 40)
        self.settings.write_text("  bundleVersion: 2.1.6\n")
        with self.assertRaisesRegex(ValueError, "version and commit"):
            PACKAGE.release_notes(downloaded, self.settings, SHA)

    def test_preflight_revalidates_the_downloaded_hap(self):
        downloaded = self.directory / "out-OpenHarmony"
        downloaded.mkdir()
        self.hap.write_bytes(archive(omit="libMajAudio.so").getvalue())
        PACKAGE.package(self.hap, self.settings, downloaded, SHA, date(2026, 12, 24))
        with self.assertRaisesRegex(ValueError, "libMajAudio.so"):
            PACKAGE.release_notes(downloaded, self.settings, SHA)


if __name__ == "__main__":
    unittest.main()
