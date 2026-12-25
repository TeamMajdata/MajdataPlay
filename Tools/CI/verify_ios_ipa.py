"""Check the signed application's metadata without unpacking the IPA on the runner."""

import plistlib
import re
import sys
from zipfile import ZipFile


def verify(ipa, version, build):
    with ZipFile(ipa) as archive:
        plists = [name for name in archive.namelist() if re.fullmatch(r"Payload/[^/]+\.app/Info\.plist", name)]
        if len(plists) != 1:
            raise ValueError(f"Expected one application Info.plist, found {len(plists)}")
        info = plistlib.loads(archive.read(plists[0]))

    for key, expected in {
        "CFBundleIdentifier": "net.majdata.majdataplay",
        "CFBundleShortVersionString": version,
        "CFBundleVersion": build,
    }.items():
        if info.get(key) != expected:
            raise ValueError(f"{key}: expected {expected!r}, found {info.get(key)!r}")
    if info.get("ITSAppUsesNonExemptEncryption") is not False:
        raise ValueError("The signed app must declare ITSAppUsesNonExemptEncryption as boolean false")
    print(f"Verified {info['CFBundleIdentifier']} {version} ({build}), exempt encryption.")


if __name__ == "__main__":
    verify(*sys.argv[1:])
