"""Regression checks for persistent macOS runner licensing and checkout cleanup."""

import base64
from contextlib import redirect_stdout
import importlib.util
import io
import json
import os
from pathlib import Path
import re
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[4]
SPEC = importlib.util.spec_from_file_location(
    "prepare_unity_license", ROOT / "Tools/CI/prepare_unity_license.py"
)
LICENSING = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(LICENSING)
IOS_SPEC = importlib.util.spec_from_file_location(
    "prepare_ios_cache", ROOT / "Tools/CI/prepare_ios_cache.py"
)
IOS_CACHE = importlib.util.module_from_spec(IOS_SPEC)
IOS_SPEC.loader.exec_module(IOS_CACHE)
SERIAL = "F4-AAAA-BBBB-CCCC-DDDD-EEEE"
ENVIRONMENT = {
    "UNITY_SERIAL": SERIAL,
    "UNITY_EMAIL": "private@example.invalid",
    "UNITY_PASSWORD": "private-password",
}
ULF = '<root><License id="Terms"/></root>'


def workflow_job(name):
    """Read one job without including any adjacent runner's steps."""
    workflow = (ROOT / ".github/workflows/main.yml").read_text(encoding="utf-8")
    match = re.search(rf"^  {re.escape(name)}:[ \t]*\n(.*?)(?=^  [\w-]+:|\Z)", workflow, re.M | re.S)
    if not match:
        raise AssertionError(f"Missing main workflow job {name}")
    return match[1]


class LicensingTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.directory = Path(self.temporary.name)
        self.license_directory = self.directory / "licenses"
        self.license_directory.mkdir()
        self.license_file = self.license_directory / "Unity_lic.ulf"

    def prepare(self, environment, run):
        output = io.StringIO()
        with redirect_stdout(output):
            LICENSING.prepare_license(Path("Unity"), self.license_directory,
                                      self.directory, environment, run)
        return output.getvalue()

    def test_decodes_gameci_legacy_serial(self):
        encoded = base64.b64encode(b"\x01\x00\x00\x00" + SERIAL.encode()).decode()
        xml = f'<root><License><DeveloperData Value="{encoded}"/></License></root>'
        self.assertEqual(LICENSING.serial_from_environment({"UNITY_LICENSE": xml}), SERIAL)

    def test_rejects_malformed_license_without_echoing_secrets(self):
        for environment in ({"UNITY_LICENSE": "private-invalid-xml"},
                            {"UNITY_SERIAL": "private-invalid-serial"}):
            with self.subTest(environment=environment), self.assertRaises(RuntimeError) as error:
                LICENSING.serial_from_environment(environment)
            self.assertNotIn("private-", str(error.exception))

    def test_existing_license_needs_no_credentials_or_activation(self):
        self.license_file.write_text(ULF)
        def unexpected_run(*args, **kwargs):
            self.fail("A persistent license must not activate again.")
        self.assertIn("Reusing", self.prepare({}, unexpected_run))

    def test_missing_system_directory_requires_explicit_admin_setup(self):
        self.license_directory.rmdir()
        with self.assertRaisesRegex(RuntimeError, "sudo install -d"):
            self.prepare(ENVIRONMENT, None)
        self.assertFalse(self.license_directory.exists())

    def test_first_activation_keeps_license_and_hides_output(self):
        def activate(command, **kwargs):
            self.assertIn(SERIAL, command)
            self.assertIn("-createProject", command)
            self.assertNotIn("-projectPath", command)
            self.assertNotIn("-returnlicense", command)
            self.assertEqual(kwargs["stdout"], subprocess.DEVNULL)
            self.assertEqual(kwargs["stderr"], subprocess.DEVNULL)
            self.license_file.write_text(ULF)
            return subprocess.CompletedProcess(command, 0)
        output = self.prepare(ENVIRONMENT, activate)
        self.assertTrue(self.license_file.exists())
        for secret in ENVIRONMENT.values():
            self.assertNotIn(secret, output)
        if os.name != "nt":
            self.assertEqual(self.license_file.stat().st_mode & 0o777, 0o600)
            log = self.directory / "license-activation.log"
            self.assertEqual(log.stat().st_mode & 0o777, 0o600)

    def test_nonzero_exit_is_not_treated_as_success(self):
        def failed_activation(command, **kwargs):
            self.license_file.write_text(ULF)
            return subprocess.CompletedProcess(command, 1)
        with self.assertRaisesRegex(RuntimeError, "exit 1"):
            self.prepare(ENVIRONMENT, failed_activation)

    def test_zero_exit_without_license_is_not_treated_as_success(self):
        with self.assertRaisesRegex(RuntimeError, "activation failed"):
            self.prepare(ENVIRONMENT, lambda command, **kwargs: subprocess.CompletedProcess(command, 0))


class IosCacheTests(unittest.TestCase):
    def test_archive_cache_is_migrated_and_patch_is_idempotent(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            project = root / "MajdataPlay/Unity-iPhone.xcodeproj/project.pbxproj"
            project.parent.mkdir(parents=True)
            script = ('mkdir -p "$CONFIGURATION_TEMP_DIR/artifacts/arm64/buildstate"\n'
                      'ln -sF "$CONFIGURATION_TEMP_DIR/artifacts" "$PROJECT_DIR/cache"\n'
                      'il2cpp --compile-cpp --cachedirectory=cache\n')
            untouched = 'shellScript = "echo unrelated";'
            project.write_text("shellScript = " + json.dumps(script) + ";\n" + untouched)
            original_cache = root / (
                "DerivedData/Build/Intermediates.noindex/ArchiveIntermediates/Unity-iPhone/"
                "IntermediateBuildFilesPath/Unity-iPhone.build/Release-iphoneos/artifacts"
            )
            original_cache.mkdir(parents=True)
            (original_cache / "object.o").write_bytes(b"native object")
            original_time = (original_cache / "object.o").stat().st_mtime_ns
            with redirect_stdout(io.StringIO()):
                IOS_CACHE.prepare_cache(project, "Release")
                once = project.read_text()
                IOS_CACHE.prepare_cache(project, "Release")
            self.assertEqual(project.read_text(), once)
            self.assertIn(untouched, once)
            self.assertNotIn(IOS_CACHE.ARCHIVE_CACHE, once)
            self.assertIn(IOS_CACHE.PERSISTENT_CACHE, once)
            persistent = root / "Il2CppBuildCache/Release/artifacts/object.o"
            self.assertEqual(persistent.read_bytes(), b"native object")
            self.assertEqual(persistent.stat().st_mtime_ns, original_time)
            self.assertFalse(original_cache.exists())

    def test_append_export_removes_duplicate_phase_references_per_target(self):
        with tempfile.TemporaryDirectory() as temporary:
            project = Path(temporary) / "MajdataPlay/Unity-iPhone.xcodeproj/project.pbxproj"
            project.parent.mkdir(parents=True)
            phase = "C62A2A42F32E085EF849CF0B"
            sources = "7F4E059C2717216D00A2CBE4"
            phases = ("buildPhases = (\n"
                      f"    {sources} /* Sources */,\n"
                      f"    {phase} /* Run Script */,\n"
                      f"    {phase} /* Run Script */,\n"
                      f"    {phase} /* Run Script */,\n"
                      ");\n"
                      "buildPhases = (\n"
                      f"    {phase} /* Shared with another target */,\n"
                      ");\n")
            script = 'il2cpp --compile-cpp --cachedirectory=cache "' + IOS_CACHE.ARCHIVE_CACHE + '"'
            project.write_text(phases + "shellScript = " + json.dumps(script) + ";\n")
            with redirect_stdout(io.StringIO()):
                IOS_CACHE.prepare_cache(project, "Release")
                once = project.read_text()
                IOS_CACHE.prepare_cache(project, "Release")
            self.assertEqual(project.read_text(), once)
            self.assertEqual(once.count(phase), 2)
            self.assertIn(f"{sources} /* Sources */,\n    {phase} /* Run Script */,", once)
            self.assertIn(f"{phase} /* Shared with another target */,", once)

    def test_unexpected_unity_layout_is_not_silently_accepted(self):
        with tempfile.TemporaryDirectory() as temporary:
            project = Path(temporary) / "project.pbxproj"
            original = 'shellScript = "echo unknown layout";'
            project.write_text(original)
            with self.assertRaises(RuntimeError):
                IOS_CACHE.prepare_cache(project, "Release")
            self.assertEqual(project.read_text(), original)


class OpenHarmonyWorkflowTests(unittest.TestCase):
    """Check the runner boundary and the handoff to the shared Nightly release."""

    def test_pull_requests_only_run_checks_on_ubuntu(self):
        job = workflow_job("build-openharmony")
        header, steps = job.split("steps:", 1)
        header = " ".join(header.split())
        self.assertIn("github.repository == 'TeamMajdata/MajdataPlay'", header)
        self.assertIn("startsWith(github.ref, 'refs/heads/')", header)
        self.assertIn("github.event_name == 'push'", header)
        self.assertIn("github.event_name == 'workflow_dispatch'", header)
        runners = re.search(r"runs-on: .*?fromJSON\(github\.event_name == 'pull_request' && "
                            r"'([^']+)' \|\| '([^']+)'\)", header)
        self.assertIsNotNone(runners)
        self.assertEqual(json.loads(runners[1]), ["ubuntu-latest"])
        self.assertCountEqual(json.loads(runners[2]), ["self-hosted", "macOS", "ARM64", "majplay-ohos"])
        self.assertIn("contents: read", header)
        self.assertIn("working-directory: projects/OpenHarmony", header)
        self.assertNotIn("secrets.", job)
        for check in ("test_openharmony.py", "test_entry_resources.py", "test_openharmony*.py",
                      "test_mac_runner.py OpenHarmonyWorkflowTests"):
            self.assertIn(check, steps)
        blocks = re.split(r"(?m)^      - ", steps)
        for step in blocks:
            if "actions/checkout@" in step:
                self.assertIn("persist-credentials: false", step)
        for action in ("submodules: recursive", "fetch_ffmpeg_lfs.sh", "build_openharmony_runner.sh",
                       "--package", "actions/upload-artifact@"):
            with self.subTest(action=action):
                step, = [block for block in blocks if action in block]
                self.assertIn("github.event_name != 'pull_request'", step)

    def test_only_the_packaged_zip_is_uploaded(self):
        job = workflow_job("build-openharmony")
        upload = job.split("actions/upload-artifact@", 1)[1]
        self.assertIn("name: out-OpenHarmony", upload)
        self.assertIn("path: ${{ runner.temp }}/${{ steps.package.outputs.name }}", upload)
        self.assertIn("compression-level: 0", upload)
        self.assertIn("if-no-files-found: error", upload)
        self.assertNotIn("archive: false", upload)
        self.assertNotIn("gh release", job)

    def test_nightly_requires_verified_openharmony_before_tagging(self):
        self.assertFalse((ROOT / ".github/workflows/openharmony.yml").exists())
        job = workflow_job("publish-nightly")
        header, steps = job.split("steps:", 1)
        needs = re.search(r"needs:\s*\[([^\]]+)\]", header)
        self.assertIsNotNone(needs)
        self.assertCountEqual(re.findall(r"[\w-]+", needs[1]),
                              ["build", "build-android", "build-apple", "build-openharmony"])
        self.assertIn("github.event_name == 'push' && !startsWith(github.ref, 'refs/tags/')", header)
        self.assertNotIn("always()", header)
        self.assertIn("digest-mismatch: error", steps)
        verify = steps.index("--release-notes collected/out-OpenHarmony")
        self.assertLess(steps.index("actions/download-artifact@"), verify)
        self.assertLess(verify, steps.index("git tag -f nightly"))
        self.assertLess(steps.index("git ls-remote"), steps.index("git tag -f nightly"))
        self.assertLess(verify, steps.index("gh release delete nightly"))
        self.assertLess(steps.index('cat "$RUNNER_TEMP/openharmony.md"'), steps.index("gh release create nightly"))
        self.assertIn("gh release upload nightly collected/**/*", steps)
        self.assertNotIn("openharmony-nightly", job)


class WorkspaceTests(unittest.TestCase):
    def test_build_jobs_fetch_ffmpeg_lfs_through_the_shared_script(self):
        for name in ("build", "build-android", "build-apple", "build-openharmony"):
            with self.subTest(job=name):
                self.assertIn("run: bash Tools/CI/fetch_ffmpeg_lfs.sh", workflow_job(name))
        script = (ROOT / "Tools/CI/fetch_ffmpeg_lfs.sh").read_text(encoding="utf-8")
        self.assertIn("for prefix in /opt/homebrew /usr/local; do", script)
        self.assertIn("brew install git-lfs", script)
        self.assertIn('git -C "$plugin" lfs pull', script)
        self.assertIn("Git LFS pointers remain", script)

    def test_mobile_and_macos_builds_use_different_runner_labels(self):
        android_job = workflow_job("build-android")
        apple_job = workflow_job("build-apple")
        self.assertIn("runs-on: [self-hosted, macOS, ARM64, majplay-android]", android_job)
        self.assertIn('runs-on: [self-hosted, macOS, ARM64, "${{ matrix.runnerLabel }}"]', apple_job)
        self.assertRegex(apple_job, r'"platform"\s*:\s*"StandaloneOSX",\s*"runnerLabel"\s*:\s*"majplay-apple"')
        self.assertRegex(apple_job, r'"platform"\s*:\s*"iOS",\s*"runnerLabel"\s*:\s*"majplay-ios"')
        self.assertNotIn("max-parallel: 1", apple_job)

    def test_self_hosted_jobs_use_only_local_caches_and_skip_aab_artifacts(self):
        android_job = workflow_job("build-android")
        apple_job = workflow_job("build-apple")
        self.assertIn("cache-disabled: true", android_job)
        self.assertNotIn("cache: 'gradle'", android_job)
        self.assertIn('flags: "--build-cache"', android_job)
        for job in (android_job, apple_job):
            self.assertNotIn("uses: actions/cache@", job)
        self.assertNotIn("Upload Play AAB outputs as workflow artifact", android_job)
        self.assertNotIn("/out/*.aab", android_job)
        self.assertIn("uses: r0adkll/upload-google-play@v1", android_job)

    def test_android_fastlane_runs_with_the_shared_frozen_lockfile(self):
        android = workflow_job("build-android")
        self.assertIn("BUNDLE_GEMFILE: ${{ github.workspace }}/projects/Android/Tools/CI/Gemfile", android)
        self.assertIn("BUNDLE_FROZEN: 'true'", android)
        self.assertIn("bundle exec fastlane build_foss", android)
        self.assertIn("bundle exec fastlane build_play", android)

    @unittest.skipIf(os.name == "nt", "Run Bash signing tests on the macOS runner.")
    def test_certificate_action_owns_the_run_scoped_keychain(self):
        workflow = (ROOT / ".github/workflows/main.yml").read_text(encoding="utf-8")
        preparation = workflow.split("      - name: Prepare temporary signing keychain\n", 1)[1]
        preparation = preparation.split("        run: |\n", 1)[1].split("\n\n", 1)[0]
        preparation = "\n".join(line[10:] for line in preparation.splitlines())
        preparation = preparation.replace("${{ github.run_id }}", "123")
        preparation = preparation.replace("${{ github.run_attempt }}", "2")
        with tempfile.TemporaryDirectory() as temporary:
            directory = Path(temporary)
            runner_temp = directory / "runner temp.with spaces"
            github_env = directory / "github-env"
            github_output = directory / "github-output"
            environment = dict(os.environ, RUNNER_TEMP=str(runner_temp), GITHUB_ENV=str(github_env),
                               GITHUB_OUTPUT=str(github_output))
            result = subprocess.run(["bash", "-c", preparation], env=environment, text=True,
                                    check=True, capture_output=True)
            self.assertEqual(github_env.read_text().splitlines(), [f"CI_KEYCHAIN={runner_temp}/majplay-123-2"])
            password = github_output.read_text().strip().removeprefix("password=")
            self.assertRegex(password, r"^[a-f0-9]{64}$")
            self.assertEqual(result.stdout.strip(), f"::add-mask::{password}")
        self.assertIn("keychain: ${{ env.CI_KEYCHAIN }}", workflow)
        self.assertIn("keychain-password: ${{ steps.signing-keychain.outputs.password }}", workflow)
        self.assertNotIn("security delete-keychain", workflow)

    @unittest.skipIf(os.name == "nt", "Run Bash/Perl Android path tests on the macOS runner.")
    def test_android_sdk_paths_are_literal_gradle_strings(self):
        workflow = (ROOT / ".github/workflows/main.yml").read_text(encoding="utf-8")
        block = workflow.split("      - name: Fix Android SDK and NDK paths\n", 1)[1]
        script = block.split("        run: |\n", 1)[1].split("\n      - name:", 1)[0]
        script = "\n".join(line[10:] for line in script.splitlines())
        script = script.replace("${{ env.UNITY_PROJECT_EXPORT_PATH }}", ".")
        script = script.replace("${{ env.UNITY_VERSION }}", "6000.3.17f1")
        with tempfile.TemporaryDirectory() as temporary:
            project = Path(temporary)
            sdk = project / "sdk-with.dots"
            unity_android = "/Applications/Unity/Hub/Editor/6000.3.17f1/PlaybackEngines/AndroidPlayer"
            gradle = project / "build.gradle"
            gradle.write_text(f'ndkPath "{unity_android}/NDK"\nsdkPath "{unity_android}/SDK"\n')
            environment = dict(os.environ, ANDROID_HOME=str(sdk))
            subprocess.run(["bash", "-c", script], cwd=project, env=environment,
                           check=True, capture_output=True)
            self.assertEqual(gradle.read_text(),
                             f'ndkPath "{sdk}/ndk/23.1.7779620"\nsdkPath "{sdk}"\n')
            self.assertIn(f"sdk.dir={sdk}\n", (project / "local.properties").read_text())

    def test_ios_export_preserves_the_native_incremental_project(self):
        apple_job = workflow_job("build-apple")
        self.assertIn('run: python3 Tools/CI/prepare_ios_export.py "$CONFIGURATION/iOS/MajdataPlay"', apple_job)
        self.assertIn("steps.ios-export.outputs.custom_parameters", apple_job)
        self.assertIn("clean: false,", apple_job)
        self.assertIn('"Release", "iOS", "DerivedData"', apple_job)

    @unittest.skipIf(os.name == "nt", "Run Bash checkout migration tests on the macOS runner.")
    def test_checkout_removes_a_submodule_deleted_by_the_new_revision(self):
        jobs = [workflow_job("build-android"), workflow_job("build-apple")]
        marker = "      - name: Clean previous job files while retaining incremental build data\n"
        for job in jobs:
            block = job.split(marker, 1)[1]
            script = block.split("        run: |\n", 1)[1].split("\n\n", 1)[0]
            script = "\n".join(line[10:] for line in script.splitlines())
            with self.subTest(job=job.splitlines()[1]), tempfile.TemporaryDirectory() as temporary:
                directory = Path(temporary)
                project = directory / "project"
                source = directory / "dependency"

                def git(repository, *arguments):
                    return subprocess.run(["git", "-C", str(repository), *arguments],
                                          check=True, capture_output=True, text=True).stdout.strip()

                for repository in (project, source):
                    repository.mkdir()
                    git(repository, "init")
                    git(repository, "config", "user.name", "CI validation")
                    git(repository, "config", "user.email", "ci@example.invalid")
                (source / "old.asmdef").write_text("{}")
                git(source, "add", ".")
                git(source, "commit", "-m", "Old dependency")
                dependency = "Assets/Plugins/MajSimai"
                git(project, "-c", "protocol.file.allow=always", "submodule", "add",
                    str(source), dependency)
                git(project, "commit", "-m", "Use the submodule")
                previous = git(project, "rev-parse", "HEAD")
                git(project, "rm", "--cached", dependency)
                (project / ".gitmodules").write_text("")
                git(project, "add", ".gitmodules")
                git(project, "commit", "-m", "Replace the submodule with a package")
                current = git(project, "rev-parse", "HEAD")
                git(project, "checkout", "--force", previous)
                environment = dict(os.environ, PROJECT_ROOT=str(project))
                cleanup_first = job.index(marker) < job.index("      - name: Checkout the repository\n")
                if cleanup_first:
                    subprocess.run(["bash", "-c", script], env=environment,
                                   check=True, capture_output=True)
                git(project, "checkout", "--force", current)
                self.assertTrue((project / dependency / "old.asmdef").exists())
                if not cleanup_first:
                    subprocess.run(["bash", "-c", script], env=environment,
                                   check=True, capture_output=True)
                self.assertFalse((project / dependency).exists(),
                                 "Removed submodules must be cleaned after checkout.")
                self.assertTrue((project / ".git/modules" / dependency / "HEAD").exists())

    @unittest.skipIf(os.name == "nt", "Run Bash checkout cleanup tests on the macOS runner.")
    def test_workflow_cleanup_preserves_git_bee_and_native_builds(self):
        workflow = (ROOT / ".github/workflows/main.yml").read_text(encoding="utf-8")
        marker = "      - name: Clean previous job files while retaining incremental build data\n"
        blocks = workflow.split(marker)[1:]
        self.assertEqual(len(blocks), 2)
        for block in blocks:
            script = block.split("        run: |\n", 1)[1].split("\n\n", 1)[0]
            script = "\n".join(line[10:] for line in script.splitlines())
            with self.subTest(script=script), tempfile.TemporaryDirectory() as temporary:
                project = Path(temporary) / "project"
                project.mkdir()
                subprocess.run(["git", "init", str(project)], check=True, capture_output=True)
                preserved = ["Library/Bee/artifact", "Release/iOS/DerivedData/object.o",
                             "Release/Android/MajdataPlay/.gradle/cache"]
                removed = ["out/old.apk", "android-publish.keystore", "Assets/Editor/UnityBuilderAction/stale.cs"]
                for relative in preserved + removed:
                    file = project / relative
                    file.parent.mkdir(parents=True, exist_ok=True)
                    file.write_text("test")
                environment = dict(os.environ, PROJECT_ROOT=str(project))
                # Run the actual workflow script, including its first-checkout guard.
                for _ in range(2):
                    subprocess.run(["bash", "-c", script], env=environment, check=True, capture_output=True)
                self.assertTrue((project / ".git/HEAD").exists())
                for relative in preserved:
                    self.assertTrue((project / relative).exists(), relative)
                for relative in removed:
                    self.assertFalse((project / relative).exists(), relative)
                environment["PROJECT_ROOT"] = str(project / "not-yet-cloned")
                subprocess.run(["bash", "-c", script], env=environment, check=True, capture_output=True)


if __name__ == "__main__":
    unittest.main(verbosity=2)
