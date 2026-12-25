"""Check that an exported player cannot contain a library, assembly or font without a notice or a known gap."""

from pathlib import Path
import sys
import tempfile
import unittest
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[4]
sys.path.insert(0, str(ROOT / "Tools/Godot"))
import third_party


FFMPEG = ROOT / "Assets/Plugins/MajdataPlay/FFmpeg/Native"
BASS = ROOT / "Assets/Plugins/Un4seen.Bass"
RUNTIME = {"System.Linq.dll", "Microsoft.CSharp.dll", "WindowsBase.dll"}
LIBRARIES = (".so", ".a", ".dll", ".dylib")


def staged_notices():
    """Return the paths written by stage_notices, without starting the engine."""
    return {*third_party.REPOSITORY, *(f"NuGet/{package}/{name}" for package, name in third_party.PACKAGES.items()),
            *(f"Fonts/{font.name}.txt" for font in third_party.fonts()), "dotnet/LICENSE.txt", "dotnet/ThirdPartyNotices.txt",
            "Godot Engine/LICENSE.txt", "Godot Engine/COPYRIGHT.txt", "Godot Engine/Texts/Apache-2.0.txt",
            "Godot Engine/Texts/OFL-1.1.txt"}


def ffmpeg_notices(folder):
    """Return the notices stored beside one platform's FFmpeg libraries."""
    return {"FFmpeg/" + path.relative_to(folder).as_posix() for path in folder.rglob("*")
            if path.is_file() and path.suffix not in (".meta", *LIBRARIES) and ".so." not in path.name}


class ThirdPartyTests(unittest.TestCase):
    def find(self, *names, staged=None):
        notices = staged_notices() | ffmpeg_notices(FFMPEG / "Android") if staged is None else staged
        return third_party.find_unlicensed(names, notices, RUNTIME)

    def test_stored_native_libraries_are_covered_on_every_platform(self):
        for platform in ("macOS", "Linux", "Windows", "Android", "iOS"):
            names = {path.name for folder in (FFMPEG, BASS) for path in (folder / platform).rglob("*")
                     if path.is_file() and (path.suffix in LIBRARIES or ".so." in path.name or path.parent.suffix == ".framework"
                                            and path.name == path.parent.stem)}
            self.assertGreater(len(names), 8, platform)
            with self.subTest(platform=platform):
                self.assertEqual(self.find(*names, staged=staged_notices() | ffmpeg_notices(FFMPEG / platform)), [])

    def test_repository_texts_exist(self):
        for name in third_party.REPOSITORY:
            self.assertTrue((ROOT / name).is_file(), name)

    def test_player_assemblies_and_fonts_are_covered(self):
        fonts = {font.name for font in third_party.fonts()}
        self.assertEqual(len(fonts), 7)
        names = ("MajdataPlay", "MajdataPlay.dll", "GodotSharp.dll", "Nito.Disposables.dll", "SQLite-net.dll", "Semver.dll",
                 "SQLitePCLRaw.core.dll", "ZString.dll", "libe_sqlite3.dylib", "libcoreclr.dylib", "libmonosgen-2.0.so",
                 "System.IO.Ports.dll", "libmajdata_curl.dylib", "libgodot_android.so", "libc++_shared.so", "classes2.dex",
                 "libgodot.a", "libMoltenVK.a", *RUNTIME)
        self.assertEqual(self.find(*fonts, *names), [])

    def test_unknown_library_is_rejected(self):
        for name in ("Unknown.dll", "libunknown.so", "Unknown.ttf", "System.Unrelated.Package.dll"):
            problem, = self.find(name)
            self.assertIn(name, problem)

    def test_missing_notice_is_rejected_unless_it_is_a_known_gap(self):
        staged = staged_notices() - {"NuGet/Newtonsoft.Json/LICENSE.md"}
        problem, = self.find("Newtonsoft.Json.dll", "DiscordRPC.dll", staged=staged)
        self.assertEqual(problem, "Newtonsoft.Json.dll is shipped without the notices of Newtonsoft.Json")

    def test_notice_of_the_bindings_does_not_cover_ffmpeg(self):
        self.assertTrue(self.find("libavcodec.63.dylib", staged=staged_notices()))

    def test_vendor_text_closes_the_bass_gap(self):
        gaps = {item.name for item in third_party.known_gaps(staged_notices() | {"bass.txt"})}
        self.assertNotIn("bass", gaps)
        self.assertIn("bass_fx", gaps)

    def test_gap_list_is_stored_beside_the_notices(self):
        with tempfile.TemporaryDirectory() as temporary:
            third_party.write_gaps(Path(temporary))
            text = (Path(temporary) / third_party.GAPS).read_text(encoding="utf-8")
        for item in third_party.COMPONENTS:
            self.assertEqual(f"{item.name}: {item.gap}" in text.splitlines(), bool(item.gap), item.name)

    def test_binaries_are_found_by_content(self):
        with tempfile.TemporaryDirectory() as temporary:
            folder = Path(temporary)
            files = {"lib/plugin.so": b"\x7fELF0000", "tool": b"\xcf\xfa\xed\xfe0000", "a.dll": b"MZ000000", "notes.dll.txt": b"text"}
            with ZipFile(folder / "player.zip", "w") as archive:
                for name, data in files.items():
                    archive.writestr(name, data)
            for name, data in files.items():
                (folder / "player" / name).parent.mkdir(parents=True, exist_ok=True)
                (folder / "player" / name).write_bytes(data)
            expected = {"plugin.so", "tool", "a.dll"}
            self.assertEqual(third_party.shipped_binaries(folder / "player.zip"), expected)
            self.assertEqual(third_party.shipped_binaries(folder / "player"), expected)

    def test_font_notice_comes_from_the_font(self):
        font, = (path for path in third_party.fonts() if path.suffix == ".ttc")
        notice = third_party.font_notice(font)
        self.assertIn("Adobe", notice)
        self.assertIn("SIL Open Font License, Version 1.1", notice)


if __name__ == "__main__":
    unittest.main()
