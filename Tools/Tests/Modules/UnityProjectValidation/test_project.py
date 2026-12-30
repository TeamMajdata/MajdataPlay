"""Check tracked Unity project files without importing the project."""

import json
from pathlib import Path
import subprocess
import unittest


ROOT = Path(__file__).resolve().parents[4]
ASSET_TYPES = (".cs", ".asmdef", ".asmref", ".unity", ".prefab", ".asset", ".mat", ".shader")


class UnityProjectTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        # The index also lists assets omitted from the sparse CI checkout.
        files = subprocess.check_output(["git", "ls-files", "-z", "--", "Assets"], cwd=ROOT)
        cls.assets = {
            path for path in files.decode("utf-8").split("\0")
            if path and not any(part.startswith(".") or part.endswith("~") for part in path.split("/"))
        }

    def test_asset_and_meta_pairs(self):
        missing = []
        for path in self.assets:
            asset = path.removesuffix(".meta")
            if not asset.endswith(ASSET_TYPES):
                continue
            partner = asset if path.endswith(".meta") else path + ".meta"
            if partner not in self.assets:
                missing.append(partner)
        if missing:
            self.fail("Missing tracked files:\n" + "\n".join(sorted(missing)))

    def test_assembly_files(self):
        for path in sorted(self.assets):
            if not path.endswith((".asmdef", ".asmref")):
                continue
            with self.subTest(path=path):
                data = json.loads((ROOT / path).read_text(encoding="utf-8-sig"))
                key = "name" if path.endswith(".asmdef") else "reference"
                self.assertIsInstance(data[key], str)
                self.assertTrue(data[key].strip())

    def test_package_manifests(self):
        for path in ("Packages/manifest.json", "Packages/packages-lock.json"):
            with self.subTest(path=path):
                data = json.loads((ROOT / path).read_text(encoding="utf-8-sig"))
                self.assertIsInstance(data["dependencies"], dict)


if __name__ == "__main__":
    unittest.main()
