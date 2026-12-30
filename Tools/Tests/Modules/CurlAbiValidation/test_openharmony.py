"""Exercise the OpenHarmony curl importer without converting the Unity project."""

import importlib.util
from pathlib import Path
import shutil
import tempfile
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[4]
SPEC = importlib.util.spec_from_file_location("convert_project", ROOT / "Tools/Tuanjie/convert_project.py")
converter = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(converter)


class OpenHarmonyCurlTests(unittest.TestCase):
    def setUp(self):
        name = converter.CURL_LIBRARY
        libraries = patch.dict(converter.PLAYER_LIBRARIES, {name: converter.PLAYER_LIBRARIES[name]}, clear=True)
        libraries.start()
        self.addCleanup(libraries.stop)
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.library = self.root / name
        self.library.parent.mkdir(parents=True)

    def test_arm64_library_and_importer(self):
        converter.check_libraries(ROOT)
        meta = self.library.with_suffix(".so.meta")
        shutil.copyfile(ROOT / (converter.CURL_LIBRARY + ".meta"), meta)
        original = meta.read_text(encoding="utf-8")
        self.assertNotIn("OpenHarmony", original)
        self.assertNotIn("enabled: 1", original)
        guid = next(line for line in original.splitlines() if line.startswith("guid: "))

        converter.enable_libraries(self.root)
        converted = meta.read_text(encoding="utf-8")
        self.assertIn(guid, converted)
        platform = converted.split("OpenHarmony: OpenHarmony", 1)[1].split("- first:", 1)[0]
        self.assertIn("enabled: 1", platform)
        self.assertIn("CPU: ARM64", platform)
        self.assertEqual(converted.count("enabled: 1"), 1)
        converter.enable_libraries(self.root)
        self.assertEqual(converted, meta.read_text(encoding="utf-8"))

    def test_missing_or_wrong_architecture_stops_conversion(self):
        with self.assertRaisesRegex(SystemExit, "libcurl.so is missing"):
            converter.check_libraries(self.root)
        self.library.write_bytes(b"\x7fELF\x02\x01" + bytes(12) + b"\x3e\x00")  # x86-64
        with self.assertRaisesRegex(SystemExit, "libcurl.so is not an arm64 library"):
            converter.check_libraries(self.root)


if __name__ == "__main__":
    unittest.main()
