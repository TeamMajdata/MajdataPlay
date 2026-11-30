import hashlib
import os
from pathlib import Path
import subprocess
import tarfile
import tempfile
import unittest


SCRIPT = Path(__file__).resolve().parents[4] / "Tools/CI/build_macos_runner.sh"


@unittest.skipIf(os.name == "nt", "The self-hosted runners use Bash and shasum.")
class GameCiRunnerTests(unittest.TestCase):
    def test_only_a_verified_release_can_be_signed_and_executed(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            tools = root / "bin"
            tools.mkdir()
            runner = root / "runner temp"
            runner.mkdir()
            cli = root / "game-ci"
            cli.write_text('#!/bin/sh\nprintf "%s\\n" "$PWD" "$@" > "$CALLS"\n')
            cli.chmod(0o755)
            archive = root / "fixture.tar.gz"
            with tarfile.open(archive, "w:gz") as bundle:
                bundle.add(cli, arcname="game-ci")
            curl = tools / "curl"
            curl.write_text('#!/bin/bash\ncp "$ARCHIVE" "${!#}"\n')
            curl.chmod(0o755)
            codesign = tools / "codesign"
            codesign.write_text('#!/bin/sh\necho "$*" >> "$SIGNING"\n'
                                'if [ "$1" = --force ]; then touch signed; fi\ntest -f signed\n')
            codesign.chmod(0o755)
            calls = root / "calls"
            signing = root / "signing"
            env = dict(os.environ, PATH=f"{tools}:{os.environ['PATH']}", RUNNER_TEMP=str(runner),
                       ARCHIVE=str(archive), CALLS=str(calls), SIGNING=str(signing),
                       GITHUB_WORKSPACE=str(root), CI_PROJECT_PATH="projects/iOS",
                       TARGET_PLATFORM="iOS", UNITY_VERSION="6000.3.17f1", CONFIGURATION="Release",
                       UNITY_BUILDER_CLI_VERSION="v0.1.77", UNITY_BUILDER_MAC_SHA256="0" * 64)
            args = ["bash", str(SCRIPT), "--version=2.1.3", "--customParameters=one two"]
            rejected = subprocess.run(args, env=env, capture_output=True)
            self.assertNotEqual(0, rejected.returncode)
            self.assertFalse(signing.exists())
            self.assertFalse(calls.exists())
            self.assertEqual([], list(runner.iterdir()))

            env["UNITY_BUILDER_MAC_SHA256"] = hashlib.sha256(archive.read_bytes()).hexdigest()
            subprocess.run(args, env=env, capture_output=True, check=True)
            self.assertEqual(signing.read_text().splitlines(),
                             ["--verify --strict game-ci", "--force --sign - game-ci", "--verify --strict game-ci"])
            self.assertEqual(calls.read_text().splitlines(),
                             [str(root), "build", "projects/iOS", "--targetPlatform=iOS",
                              "--engineVersion=6000.3.17f1", "--versioningStrategy=Custom",
                              "--buildName=MajdataPlay", "--buildsPath=projects/iOS/Release",
                              "--skipActivation", "--version=2.1.3", "--customParameters=one two"])
            self.assertEqual([], list(runner.iterdir()))
