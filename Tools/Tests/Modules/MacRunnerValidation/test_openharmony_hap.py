"""Exercise the OpenHarmony CI package check using synthetic ZIP data only."""

import importlib.util
import io
import json
from pathlib import Path
import unittest
from zipfile import BadZipFile, ZipFile

ROOT = Path(__file__).resolve().parents[4]
SPEC = importlib.util.spec_from_file_location("verify_openharmony_hap", ROOT / "Tools/CI/verify_openharmony_hap.py")
HAP = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(HAP)

APP = {"bundleName": "net.majdata.majdataplay"}
MODULE = {
    "name": "entry", "type": "entry", "mainElement": "TuanjiePlayerAbility",
    "abilities": [{"name": "TuanjiePlayerAbility"}],
}
ARM64 = b"\x7fELF\x02\x01\x01" + bytes(9) + b"\x03\x00\xb7\x00" + bytes(44)


def archive(app=APP, module=MODULE, omit=None, override=None):
    """Build a minimal HAP fixture with one optional library omission or replacement."""
    data = io.BytesIO()
    with ZipFile(data, "w") as package:
        if module is not None:
            package.writestr("module.json", json.dumps({"app": app, "module": module}))
        for name in HAP.LIBRARIES:
            if name != omit:
                package.writestr(f"libs/arm64-v8a/{name}", (override or {}).get(name, ARM64))
        package.writestr("ets/modules.abc", b"test bytecode")
    return data


class OpenHarmonyHapTests(unittest.TestCase):
    def test_valid_package(self):
        HAP.verify(archive())

    def test_wrong_application_or_entry_point(self):
        with self.assertRaisesRegex(ValueError, "bundleName"):
            HAP.verify(archive(app={"bundleName": "other.app"}))
        for field, value in [("name", "other"), ("type", "feature"), ("mainElement", "Other"), ("abilities", [])]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                HAP.verify(archive(module=dict(MODULE, **{field: value})))

    def test_requires_manifest_and_all_player_libraries(self):
        with self.assertRaisesRegex(ValueError, "module.json"):
            HAP.verify(archive(module=None))
        for name in ("libSkiaSharp.so", "libgilzoide-sqlite-net.so", "libMajAudio.so", "libcurl.so", "libavcodec.so"):
            with self.subTest(library=name), self.assertRaisesRegex(ValueError, name):
                HAP.verify(archive(omit=name))

    def test_wrong_architecture_lfs_pointer_and_truncated_elf(self):
        x86_64 = ARM64[:18] + b"\x3e\x00" + ARM64[20:]
        for data in (x86_64, b"version https://git-lfs.github.com/spec/v1\n", ARM64[:20]):
            with self.subTest(data=data), self.assertRaisesRegex(ValueError, "libavcodec.so"):
                HAP.verify(archive(override={"libavcodec.so": data}))

    def test_invalid_zip_and_corrupt_payload(self):
        with self.assertRaises(BadZipFile):
            HAP.verify(io.BytesIO(b"invalid archive"))
        corrupt = archive().getvalue().replace(b"test bytecode", b"dead bytecode")
        with self.assertRaisesRegex(ValueError, "integrity"):
            HAP.verify(io.BytesIO(corrupt))


if __name__ == "__main__":
    unittest.main()
