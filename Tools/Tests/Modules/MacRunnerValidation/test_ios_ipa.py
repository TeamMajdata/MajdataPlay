"""Exercise the same IPA metadata check used before a CI artifact can be published."""

import importlib.util
import io
from pathlib import Path
import plistlib
import unittest
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[4]
SPEC = importlib.util.spec_from_file_location("verify_ios_ipa", ROOT / "Tools/CI/verify_ios_ipa.py")
IPA = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(IPA)


class IpaTests(unittest.TestCase):
    INFO = {"CFBundleIdentifier": "net.majdata.majdataplay", "CFBundleShortVersionString": "2.1.3",
            "CFBundleVersion": "6241", "ITSAppUsesNonExemptEncryption": False}

    def archive(self, info, apps=("MajdataPlay",)):
        data = io.BytesIO()
        with ZipFile(data, "w") as archive:
            for app in apps:
                archive.writestr(f"Payload/{app}.app/Info.plist", plistlib.dumps(info, fmt=plistlib.FMT_BINARY))
            archive.writestr("Payload/MajdataPlay.app/Frameworks/UnityFramework.framework/Info.plist", b"unused")
        return data

    def test_signed_app(self):
        IPA.verify(self.archive(self.INFO), "2.1.3", "6241")

    def test_missing_or_wrong_declaration_and_stale_archive(self):
        key = "ITSAppUsesNonExemptEncryption"
        invalid = [{k: v for k, v in self.INFO.items() if k != key}]
        invalid.extend(dict(self.INFO, **{key: value}) for value in [True, "false", 0])
        invalid.extend(dict(self.INFO, **{field: "wrong"}) for field in self.INFO if field != key)
        for metadata in invalid:
            with self.subTest(metadata=metadata), self.assertRaises(ValueError):
                IPA.verify(self.archive(metadata), "2.1.3", "6241")

    def test_requires_one_main_application(self):
        for apps in [(), ("First", "Second")]:
            with self.subTest(apps=apps), self.assertRaises(ValueError):
                IPA.verify(self.archive(self.INFO, apps), "2.1.3", "6241")


if __name__ == "__main__":
    unittest.main()
