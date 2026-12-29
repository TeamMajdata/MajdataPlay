"""Check the OpenHarmony entry package and its native libraries without extracting it."""

import argparse
from collections import Counter
import importlib.util
import json
from pathlib import Path
from zipfile import BadZipFile, ZipFile
import zlib

TOOLS = Path(__file__).resolve().parents[1]
SPEC = importlib.util.spec_from_file_location("convert_project", TOOLS / "Tuanjie/convert_project.py")
converter = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(converter)

ABILITY = "TuanjiePlayerAbility"
# SQLite and SkiaSharp already have OpenHarmony importers and bypass the converter's library list.
LIBRARIES = {Path(path).name for path in converter.PLAYER_LIBRARIES} | {
    "libgilzoide-sqlite-net.so", "libSkiaSharp.so",
}


def verify_manifest(manifest):
    """Check the merged app and module configuration in the built package."""
    if not isinstance(manifest, dict):
        raise ValueError("Expected a JSON object in module.json")
    app = manifest.get("app")
    if not isinstance(app, dict) or app.get("bundleName") != converter.BUNDLE_NAME:
        raise ValueError(f"Expected app.bundleName {converter.BUNDLE_NAME} in module.json")
    module = manifest.get("module")
    if not isinstance(module, dict) or module.get("name") != "entry" or module.get("type") != "entry":
        raise ValueError("Expected an entry module named entry in module.json")
    if module.get("mainElement") != ABILITY:
        raise ValueError(f"Expected module.mainElement {ABILITY} in module.json")
    abilities = module.get("abilities")
    if not isinstance(abilities, list) or not any(
        isinstance(ability, dict) and ability.get("name") == ABILITY for ability in abilities
    ):
        raise ValueError(f"Missing {ABILITY} in module.abilities")


def verify(hap):
    """Validate the ZIP integrity, player identity and required ARM64 shared objects."""
    with ZipFile(hap) as archive:
        counts = Counter(archive.namelist())
        if counts["module.json"] != 1:
            raise ValueError(f"Expected one module.json, found {counts['module.json']}")
        verify_manifest(json.loads(archive.read("module.json")))
        for name in sorted(LIBRARIES):
            path = f"libs/arm64-v8a/{name}"
            if counts[path] != 1:
                raise ValueError(f"Expected one {path}, found {counts[path]}")
            with archive.open(path) as library:
                header = library.read(64)
            # ELF64, little-endian, ET_DYN, EM_AARCH64.
            if len(header) != 64 or header[:6] != b"\x7fELF\x02\x01" or header[16:20] != b"\x03\x00\xb7\x00":
                raise ValueError(f"{path} is not an ARM64 ELF shared library")
        if archive.testzip() is not None:
            raise ValueError("HAP failed the ZIP integrity check")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("hap", type=Path)
    args = parser.parse_args()
    try:
        verify(args.hap)
    except (BadZipFile, OSError, ValueError, RuntimeError, EOFError, zlib.error) as error:
        parser.exit(1, f"HAP validation failed: {error}\n")
    print(f"Verified {converter.BUNDLE_NAME} entry module and {len(LIBRARIES)} ARM64 libraries.")
