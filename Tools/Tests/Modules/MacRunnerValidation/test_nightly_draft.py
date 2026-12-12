"""Run the nightly release guards against local gh responses without publishing anything."""

import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import textwrap
import unittest


WORKFLOW = Path(__file__).resolve().parents[4] / ".github/workflows/nightly-draft.yml"
COMMIT = "a" * 40


def step(name):
    """Extract a literal run block from the workflow."""
    job = WORKFLOW.read_text(encoding="utf-8").split("      - name: " + name + "\n", 1)[1]
    return textwrap.dedent(job.split("        run: |\n", 1)[1].split("\n      - name:", 1)[0])


@unittest.skipUnless(shutil.which("bash") and shutil.which("jq"), "Requires Bash and jq")
class NightlyDraftTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        (self.root / "runner temp").mkdir()
        self.source = {"databaseId": 4, "body": f"Automated nightly build.\nCommit: {COMMIT}\n",
                       "assets": [{"id": 5, "name": "one.zip", "size": 1, "digest": "sha256:abc"}]}

    def run_step(self, script, release):
        # Use a shell function so a real gh binary is never called, even on an authenticated runner.
        stub = r"""
            gh() {
              case "$1 $2" in
                'api repos/owner/repo/git/ref/tags/nightly') printf 'commit\t%s\n' "$SHA" ;;
                'release view')
                  if [[ "$5" == "isDraft" ]]; then echo true; else cat response.json; fi ;;
                *) exit 99 ;;
              esac
            }
        """
        if os.name == "nt":
            stub += '\njq() { command jq -b "$@"; }\n'
        (self.root / "response.json").write_text(json.dumps(release), encoding="utf-8")
        env = dict(os.environ, RUNNER_TEMP="runner temp", GH_REPO="owner/repo", SOURCE_TAG="nightly",
                   GITHUB_ENV="env", GITHUB_OUTPUT="output", SHA=COMMIT)
        return subprocess.run([shutil.which("bash"), "-c", stub + "\n" + script], cwd=self.root,
                              env=env, capture_output=True, text=True)

    def resolve(self):
        return self.run_step(step("Resolve the nightly release and its commit"), self.source)

    def test_prepares_runner_path_and_rejects_replaced_assets(self):
        result = self.resolve()
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertIn("ASSETS_DIR=runner temp/nightly-assets", (self.root / "env").read_text())
        self.assertIn(f"commit_sha={COMMIT}", (self.root / "output").read_text())
        guard = step("Create the draft release").split("stamp=", 1)[0]
        self.assertEqual(self.run_step(guard, self.source).returncode, 0)
        self.assertIn("assets changed", self.run_step(guard, dict(self.source, databaseId=7)).stdout)
        self.source["assets"][0]["id"] = 8
        self.assertIn("assets changed", self.run_step(guard, self.source).stdout)

    def test_verifies_downloaded_snapshot_even_when_filename_matches(self):
        self.assertEqual(self.resolve().returncode, 0)
        verify = step("Verify the draft matches the nightly release").replace("${{ steps.draft.outputs.tag }}", "copy")
        result = self.run_step(verify, self.source)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.source["assets"][0]["digest"] = "sha256:def"
        self.assertNotEqual(self.run_step(verify, self.source).returncode, 0)

    def test_tag_moves_before_release_is_replaced(self):
        self.source["body"] = "Commit: " + "b" * 40
        result = self.resolve()
        self.assertNotEqual(result.returncode, 0)
        self.assertIn("publication is incomplete", result.stdout)

    def test_automated_release_is_still_waiting_for_uploads(self):
        self.source["assets"] = []
        self.assertNotEqual(self.resolve().returncode, 0)


if __name__ == "__main__":
    unittest.main()
