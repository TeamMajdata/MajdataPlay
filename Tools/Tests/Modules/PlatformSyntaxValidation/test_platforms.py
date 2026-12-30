"""Exercise the built validator on tracked sources in a disposable Git repository."""

from pathlib import Path
import subprocess
import tempfile
import unittest


PROJECT = Path(__file__).resolve().with_name("PlatformSyntaxValidation.csproj")


class PlatformSyntaxTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        (self.root / "Assets").mkdir()
        subprocess.run(["git", "init", "-q"], cwd=self.root, check=True)

    def validate(self):
        subprocess.run(["git", "add", "Assets"], cwd=self.root, check=True)
        return subprocess.run(
            ["dotnet", "run", "--no-build", "--project", str(PROJECT)],
            cwd=self.root, capture_output=True, text=True, timeout=60,
        )

    def test_invalid_platform_branches_are_reported(self):
        cases = {
            "Windows": "UNITY_STANDALONE_WIN && !UNITY_64 && ENABLE_MONO && !UNITY_EDITOR",
            "Windows 64-bit": "UNITY_STANDALONE_WIN && UNITY_64 && !UNITY_EDITOR && ENABLE_IL2CPP",
            "Linux": "UNITY_STANDALONE_LINUX && UNITY_64 && ENABLE_IL2CPP && !UNITY_EDITOR",
            "macOS": "UNITY_STANDALONE_OSX && ENABLE_MONO && !UNITY_EDITOR && UNITY_6000_3_OR_NEWER",
            "Android": "UNITY_ANDROID && !UNITY_64 && ENABLE_IL2CPP && DEVELOPMENT_BUILD",
            "Android 64-bit": "UNITY_ANDROID && UNITY_64 && ENABLE_IL2CPP && !DEBUG",
            "iOS": "UNITY_IOS && __STATIC_LINKING__ && !UNITY_EDITOR && !DEBUG",
            "OpenHarmony": "UNITY_OPENHARMONY && !UNITY_6000_0_OR_NEWER && !UNITY_EDITOR",
            "Editor WIN": "UNITY_EDITOR_WIN && UNITY_ANDROID && UNITY_INCLUDE_TESTS",
            "Editor LINUX": "UNITY_EDITOR_LINUX && UNITY_EDITOR",
            "Editor OSX": "UNITY_EDITOR_OSX && UNITY_IOS",
        }
        for label, condition in cases.items():
            path = self.root / "Assets" / f"{label}.cs"
            path.write_text(f"#if {condition}\nclass Broken {{ int value = ; }}\n#endif\n", encoding="utf-8")
        result = self.validate()
        self.assertEqual(result.returncode, 1, result)
        for label in cases:
            with self.subTest(label=label):
                line = next((s for s in result.stderr.splitlines() if f"{label}.cs(2," in s), "")
                self.assertIn("CS1525", line, result.stderr)
                self.assertIn(label, line.split("[")[-1])

    def test_inactive_syntax_and_unresolved_types_are_ignored(self):
        (self.root / "Assets" / "Valid.cs").write_text(
            "#if UNITY_EDITOR && !UNITY_EDITOR\nclass Broken { int value = ; }\n"
            "#else\nclass Valid : MissingUnityType {}\n#endif\n", encoding="utf-8",
        )
        result = self.validate()
        self.assertEqual(result.returncode, 0, result)


if __name__ == "__main__":
    unittest.main()
