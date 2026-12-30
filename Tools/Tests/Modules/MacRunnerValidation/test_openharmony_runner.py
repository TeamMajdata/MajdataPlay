"""Exercise the real runner script with a temporary checkout and a stand-in for Tuanjie."""

import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest

from test_openharmony_hap import archive


ROOT = Path(__file__).resolve().parents[4]
BUILD = "Tools/CI/build_openharmony_runner.sh"


class OpenHarmonyRunnerTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        workspace = Path(temporary.name)
        self.source = workspace / "projects/OpenHarmony"
        self.output = workspace / "out/OpenHarmony/MajdataPlay.hap"
        self.output.parent.mkdir(parents=True)
        self.output.write_bytes(b"previous package")
        for path in (BUILD, "Tools/CI/verify_openharmony_hap.py", "Tools/Tuanjie/convert_project.py"):
            target = self.source / path
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(ROOT / path, target)
        (self.source / "Tools/Tuanjie/prepare_project.py").write_text(
            "from pathlib import Path\nimport sys\nPath(sys.argv[1]).mkdir(exist_ok=True)\n"
        )

        editor = workspace / "Fake Editor"
        editor.write_text("""#!/usr/bin/env python3
import os
from pathlib import Path
import sys

def argument(flag):
    return sys.argv[sys.argv.index(flag) + 1]

assert argument("-buildTarget") == "OpenHarmony"
assert argument("-executeMethod") == "MajdataPlay.Editor.OpenHarmonyBuild.Build"
assert Path(argument("-projectPath")).is_dir()
assert Path(argument("-projectPath")).parent.samefile(Path.cwd().parent)
assert "-development" not in sys.argv and "-exportProject" not in sys.argv
assert "OHOS_KEYSTORE" not in os.environ and "OHOS_KEY_PASSWORD" not in os.environ
assert Path(os.environ["NPM_CONFIG_USERCONFIG"]).parent == Path(os.environ["RUNNER_TEMP"])
if os.environ["RESULT"] == "unlicensed":
    Path(argument("-logFile")).write_text("private details: No valid Unity Editor license found.")
    sys.exit(1)
if os.environ["RESULT"] == "failed":
    sys.exit(101)
if os.environ["RESULT"] != "missing":
    Path(argument("-outputPath")).write_bytes(Path("fixture.hap").read_bytes())
""")
        editor.chmod(0o700)
        deveco = workspace / "DevEco Studio.app"
        (deveco / "Contents").mkdir(parents=True)
        self.environment = dict(os.environ, GITHUB_WORKSPACE=str(workspace), RUNNER_TEMP=str(workspace),
                                TUANJIE_EDITOR=str(editor), DEVECO_HOME=str(deveco),
                                OHOS_KEYSTORE="unused", OHOS_KEY_PASSWORD="unused")

    def build(self, result):
        return subprocess.run(["bash", BUILD], cwd=self.source, env=dict(self.environment, RESULT=result),
                              stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)

    def test_replaces_the_previous_hap_only_after_validation(self):
        package = archive().getvalue()
        (self.source / "fixture.hap").write_bytes(package)
        run = self.build("success")
        self.assertEqual(run.returncode, 0, run.stdout)
        self.assertEqual(self.output.read_bytes(), package)

    def test_reports_only_the_current_license_failure_without_printing_the_log(self):
        run = self.build("unlicensed")
        self.assertEqual(run.returncode, 1)
        self.assertIn("Activate Tuanjie", run.stdout)
        self.assertNotIn("private details", run.stdout)
        retry = self.build("failed")
        self.assertEqual(retry.returncode, 101)
        self.assertNotIn("Activate Tuanjie", retry.stdout)
        self.assertIn("code 101", retry.stdout)

    def test_rejects_missing_or_incomplete_output_and_propagates_failure(self):
        (self.source / "fixture.hap").write_bytes(archive(omit="libSkiaSharp.so").getvalue())
        for result, code in (("missing", 1), ("incomplete", 1), ("failed", 101)):
            with self.subTest(result=result):
                run = self.build(result)
                self.assertEqual(run.returncode, code, run.stdout)
                self.assertEqual(self.output.read_bytes(), b"previous package")


if __name__ == "__main__":
    unittest.main()
