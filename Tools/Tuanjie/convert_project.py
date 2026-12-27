#!/usr/bin/env python3
"""Converts a copy of the project from Unity 6000.3 to the 2022.3 formats that Tuanjie 1.11 reads.

Run it through prepare_project.py. It edits files in place, so it refuses directories without the copy marker.
Every step is idempotent; the source project is the original, so nothing is backed up in the copy.
"""

import json
import re
import shutil
import sys
from collections import Counter
from pathlib import Path

MARKER = ".tuanjie-copy"
TOOLS = Path(__file__).resolve().parent
EDITOR_VERSION = "2022.3.62t21"
EDITOR_REVISION = "80f75e1f1513"
PLATFORM = "OpenHarmony"
# MajEnv opens Download/<bundle name>, so it must stay equal to the Android package name.
BUNDLE_NAME = "net.majdata.majdataplay"

# Text assets that hold serialized Unity objects.
YAML_SUFFIXES = {
    ".anim", ".asset", ".controller", ".cubemap", ".fontsettings", ".mask", ".mat", ".mesh", ".overrideController",
    ".physicMaterial", ".physicsMaterial2D", ".playable", ".prefab", ".preset", ".renderTexture", ".spriteatlas",
    ".spriteatlasv2", ".unity",
}

# Class ID -> (type, Unity 6000.3 version, 2022.3 version or None when 2022.3 writes no version).
# Tuanjie numbers some of its own formats with the same values as Unity 6, so a kept number would be misread.
OBJECT_VERSIONS = {
    b"28": ("Texture2D", b"4", b"2"),
    b"43": ("Mesh", b"12", b"11"),
    b"84": ("RenderTexture", b"6", b"5"),
    b"95": ("Animator", b"7", b"5"),
    b"104": ("RenderSettings", b"10", b"9"),
    b"120": ("LineRenderer", b"3", b"2"),
    b"157": ("LightmapSettings", b"13", b"12"),
    b"212": ("SpriteRenderer", b"2", None),
}
MONO_BEHAVIOUR = b"114"

# TextWrappingModes: NoWrap, Normal, PreserveWhitespace, PreserveWhitespaceNoWrap.
WRAPPING_MODES = {b"0": b"0", b"1": b"1", b"2": b"1", b"3": b"0"}
KERN_FEATURE = b"6e72656b"

# Assets that need Unity 6 or a package the copy does not install.
REMOVED_ASSETS = [
    "Assets/Tests",
    "Assets/Plugins/MajdataPlay/FFmpeg/Tests",
    "Assets/Resources/GraphicsStates",
    "Assets/TextMesh Pro/Shaders/*.shadergraph",
]
REMOVED_SETTINGS = ["MultiplayerManager.asset", "URPProjectSettings.asset"]

FFMPEG = "Assets/Plugins/MajdataPlay/FFmpeg"

# Unity 6 rejects the platform name, so the repository cannot name it in these assemblies or in the importers below.
PLAYER_ASMDEFS = [
    "ThirdParty/SkiaForUnity/SkiaSharp-Bindings/SkiaSharp.asmdef",
    "ThirdParty/SkiaForUnity/Runtime/SkiaSharp.Unity.asmdef",
    f"{FFMPEG}/AutoGen/Runtime/FFmpeg.AutoGen.asmdef",
    f"{FFMPEG}/Runtime/MajdataPlay.FFmpeg.asmdef",
    f"{FFMPEG}/Recording/Runtime/MajdataPlay.FFmpeg.Recording.asmdef",
]
FFMPEG_LIBRARIES = [
    f"{FFMPEG}/Native/OpenHarmony/arm64-v8a/{name}" for name in (
        "libavcodec.so", "libavdevice.so", "libavfilter.so", "libavformat.so", "libavutil.so", "libswresample.so",
        "libswscale.so", "libFFmpegUnityBridge.so")
]
AUDIO_LIBRARY = "Assets/Plugins/OpenHarmony/MajAudio/arm64-v8a/libMajAudio.so"
CURL_LIBRARY = "Assets/Plugins/MajdataPlay/Net/Curl/Plugins/OpenHarmony/arm64-v8a/libcurl.so"
# Every library that a package must contain -> the command that provides it.
PLAYER_LIBRARIES = {
    **dict.fromkeys(FFMPEG_LIBRARIES, "git submodule update --init --recursive"),
    AUDIO_LIBRARY: "python3 Tools/Native/MajAudio/build.py --ohos",
    CURL_LIBRARY: "./scripts/build-openharmony.sh in libcurl-unity, then copy the output as in Tools/Tuanjie/README.md",
}
# Every native library of the player uses the importer settings of the SQLite library, but keeps its GUID and preload flag.
LIBRARY_IMPORTER = TOOLS / "SQLite" / "libgilzoide-sqlite-net.so.meta"

# Unity 2023.2 renamed FormatUsage, and the FFmpeg plugin uses the new name.
FORMAT_USAGE_USER = f"{FFMPEG}/Recording/Runtime/Internal/CaptureGpuConverter.cs"
FORMAT_USAGE_ALIAS = "global using GraphicsFormatUsage = UnityEngine.Experimental.Rendering.FormatUsage;\n"

# com.unity.modules.vectorgraphics importer (Unity 6) -> SVGImporter of com.unity.vectorgraphics 2.0.
SVG_IMPORTER = b"script: {fileID: 12408, guid: 0000000000000000e000000000000000, type: 0}"
SVG_IMPORTER_2022 = b"script: {fileID: 11500000, guid: a57477913897c46af95d590f580878bd, type: 3}"

# PluginImporter platform names of version 3 -> the group and name pair of version 2.
PLUGIN_PLATFORMS = {
    "Any": "Any: ",
    "Editor": "Editor: Editor",
    "Android": "Android: Android",
    "iOS": "iPhone: iOS",
    "WebGL": "WebGL: WebGL",
    "WindowsStoreApps": "Windows Store Apps: WindowsStoreApps",
    "Win": "Standalone: Win",
    "Win64": "Standalone: Win64",
    "Linux64": "Standalone: Linux64",
    "OSXUniversal": "Standalone: OSXUniversal",
}

counts = Counter()


def fail(message):
    sys.exit(f"convert_project: {message}")


def convert_object(class_id, lines):
    """Converts the lines of one serialized object. The first line is its '--- !u!' header."""
    if class_id in OBJECT_VERSIONS:
        name, new, old = OBJECT_VERSIONS[class_id]
        line = b"  serializedVersion: " + new
        # Only the object's own version, never a nested one: it is indented by exactly two spaces.
        for index, text in enumerate(lines):
            if text.rstrip(b"\r\n") != line:
                continue
            ending = text[len(line):]
            lines[index] = b"" if old is None else b"  serializedVersion: " + old + ending
            if name == "LightmapSettings":
                # 2022.3 bakes automatically unless told otherwise.
                lines[index] += b"  m_GIWorkflowMode: 1" + ending
            counts[f"{name} version"] += 1
            break
        return lines
    if class_id == MONO_BEHAVIOUR:
        return convert_text_component(lines)
    return lines


def convert_text_component(lines):
    """Adds the TextMesh Pro 3.0 fields next to the renamed ones of the Unity 6 version, which 3.0 ignores."""
    fields = {}
    for index, text in enumerate(lines):
        if len(text) > 200:
            continue
        match = re.match(rb"  (m_TextWrappingMode|m_enableWordWrapping|m_enableKerning|m_ActiveFontFeatures): *(\w*)(\r?\n)",
                         text)
        if match:
            fields[match[1]] = (index, match[2], match[3])
    if b"m_ActiveFontFeatures" in fields and b"m_enableKerning" in fields:
        features = fields[b"m_ActiveFontFeatures"][1]
        index, value, ending = fields[b"m_enableKerning"]
        # An all-zero feature list means that Unity 6 has not migrated the old field yet.
        if KERN_FEATURE in features and value == b"0":
            lines[index] = b"  m_enableKerning: 1" + ending
            counts["TMP kerning"] += 1
    if b"m_TextWrappingMode" in fields and b"m_enableWordWrapping" not in fields:
        index, value, ending = fields[b"m_TextWrappingMode"]
        if value not in WRAPPING_MODES:
            fail(f"unknown m_TextWrappingMode {value!r}")
        lines[index] += b"  m_enableWordWrapping: " + WRAPPING_MODES[value] + ending
        counts["TMP word wrapping"] += 1
        if value in (b"2", b"3"):
            counts["TMP wrapping modes that lose whitespace preservation"] += 1
    return lines


def convert_yaml(data):
    """Converts a serialized asset object by object."""
    if not data.startswith(b"%YAML"):
        return data
    output = []
    block = []
    class_id = None
    for line in data.splitlines(keepends=True):
        if line.startswith(b"--- !u!"):
            output += convert_object(class_id, block)
            block = []
            class_id = line[7:].split(b" ", 1)[0]
        block.append(line)
    output += convert_object(class_id, block)
    return b"".join(output)


def convert_plugin_importer(text, path):
    """Rewrites the platformData map of PluginImporter version 3 as the list of version 2."""
    head, body = text.split("\n  platformData:\n", 1)
    entries = []
    platform = None
    tail = []
    for line in body.splitlines():
        match = re.fullmatch(r"    (\S[^:]*):", line)
        if match and not tail:
            platform = [match[1], []]
            entries.append(platform)
        elif line.startswith("      ") and platform and not tail:
            platform[1].append(line)
        else:
            tail.append(line)
    output = []
    for name, lines in entries:
        if name not in PLUGIN_PLATFORMS:
            fail(f"unknown plugin platform {name} in {path}")
        settings = [line for line in lines if line.startswith("        ")]
        if name == "Any" and settings:
            # Version 2 keeps the exclusions of "any platform" in a separate, disabled entry.
            excludes = [line for line in settings if re.match(r"        '?Exclude ", line)]
            if len(excludes) != len(settings):
                fail(f"unknown Any settings in {path}")
            output += ["  - first:", "      : Any", "    second:", "      enabled: 0", "      settings:", *excludes]
            lines = [line for line in lines if line not in settings]
            lines = ["      settings: {}" if line == "      settings:" else line for line in lines]
        output += ["  - first:", f"      {PLUGIN_PLATFORMS[name]}", "    second:", *lines]
    head = head.replace("\n  serializedVersion: 3", "\n  serializedVersion: 2", 1)
    counts["plugin importers"] += 1
    return "\n".join([head, "  platformData:", *output, *tail]) + "\n"


def convert_meta(data, path):
    if SVG_IMPORTER in data:
        counts["SVG importers"] += 1
        return data.replace(SVG_IMPORTER, SVG_IMPORTER_2022)
    if b"\nPluginImporter:" in data and b"\n  serializedVersion: 3" in data:
        return convert_plugin_importer(data.decode().replace("\r\n", "\n"), path).encode()
    return data


def convert_assets(root):
    for top in ("Assets", "ThirdParty"):
        for path in sorted((root / top).rglob("*")):
            if path.suffix == ".meta" and path.is_file():
                data = path.read_bytes()
                converted = convert_meta(data, path)
            elif path.suffix in YAML_SUFFIXES and path.is_file():
                data = path.read_bytes()
                converted = convert_yaml(data)
            else:
                continue
            if converted != data:
                path.write_bytes(converted)
                counts["files changed"] += 1


def remove_assets(root):
    for pattern in REMOVED_ASSETS:
        for path in list(root.glob(pattern)):
            if path.is_dir():
                shutil.rmtree(path)
            else:
                path.unlink()
            path.with_name(path.name + ".meta").unlink(missing_ok=True)
            counts["removed assets"] += 1


def check_libraries(root):
    """Stops before a package is built that could not load its libraries."""
    for name, command in PLAYER_LIBRARIES.items():
        path = root / name
        if not path.is_file():
            fail(f"{name} is missing; run: {command}")
        with path.open("rb") as file:
            header = file.read(20)
        if name in FFMPEG_LIBRARIES and header.startswith(b"version https://git"):
            fail(f"{name} is a Git LFS pointer; run: git -C {FFMPEG} lfs pull")
        # ELF, 64-bit, little-endian, machine type AArch64.
        if header[:6] != b"\x7fELF\x02\x01" or header[18:] != b"\xb7\x00":
            fail(f"{name} is not an arm64 library")


def enable_libraries(root):
    """Gives the libraries that the repository disables for every platform their OpenHarmony importer."""
    template = LIBRARY_IMPORTER.read_text(encoding="utf-8")
    for name in PLAYER_LIBRARIES:
        path = root / (name + ".meta")
        if not path.is_file():
            fail(f"{name}.meta is missing")
        data = path.read_bytes()
        converted = template
        # The graphics bridge must be preloaded, because it extends the creation of the Vulkan device.
        for pattern in (r"^guid: [0-9a-f]{32}$", r"^  isPreloaded: [01]$"):
            original = re.search(pattern, data.decode().replace("\r\n", "\n"), re.MULTILINE)
            if original is None:
                fail(f"{name}.meta has an unknown format")
            converted = re.sub(pattern, original[0], converted, count=1, flags=re.MULTILINE)
        converted = converted.encode()
        if converted != data:
            path.write_bytes(converted)
            counts["OpenHarmony library importers"] += 1


def patch_asmdefs(root):
    for name in PLAYER_ASMDEFS:
        path = root / name
        assembly = json.loads(path.read_text(encoding="utf-8-sig"))
        if PLATFORM not in assembly["includePlatforms"]:
            assembly["includePlatforms"].append(PLATFORM)
            path.write_text(json.dumps(assembly, indent=4) + "\n", encoding="utf-8")
            counts["assembly definitions"] += 1


def add_format_usage_alias(root):
    path = root / FORMAT_USAGE_USER
    if "UNITY_2023_2_OR_NEWER" in path.read_text(encoding="utf-8-sig"):
        return
    path.with_name("GraphicsFormatUsageAlias.cs").write_text(FORMAT_USAGE_ALIAS)
    counts["compatibility aliases"] += 1


class Settings:
    """A project settings file that is edited by exact lines, so a changed format stops the preparation."""

    def __init__(self, root, name):
        self.path = root / "ProjectSettings" / name
        self.text = self.path.read_bytes().decode().replace("\r\n", "\n")

    def replace(self, old, new, optional=False):
        found = self.text.count(old)
        if found == 1:
            self.text = self.text.replace(old, new)
        elif found or not optional:
            fail(f"expected one {old!r} in {self.path.name}, found {found}")

    def add_key(self, section, entry):
        """Adds a platform entry to a map or list of the player settings."""
        if self.text.count(f"\n  {section}: {{}}\n") == 1 or self.text.count(f"\n  {section}: []\n") == 1:
            self.text = re.sub(rf"\n  {section}: (\{{\}}|\[\])\n", lambda _: f"\n  {section}:\n{entry}\n", self.text)
            return
        self.replace(f"\n  {section}:\n", f"\n  {section}:\n{entry}\n")

    def save(self):
        self.path.write_bytes(self.text.encode())


def convert_player_settings(root):
    player = Settings(root, "ProjectSettings.asset")
    if "\n  serializedVersion: 28\n" not in player.text:
        # An unchanged file is copied again only when it differs, so a converted one is already complete.
        if f"    {PLATFORM}: {BUNDLE_NAME}\n" in player.text:
            return
        fail("ProjectSettings.asset has an unknown version; check what the new Unity version changed")
    player.replace("\n  serializedVersion: 28\n", "\n  serializedVersion: 26\n")
    player.text = re.sub(
        r"  - serializedVersion: 3\n    m_BuildTarget: (\w+)\n    m_Formats: (\d\d)000000\n",
        lambda match: f"  - m_BuildTarget: {match[1]}\n    m_Format: {int(match[2], 16)}\n", player.text)
    player.add_key("applicationIdentifier", f"    {PLATFORM}: {BUNDLE_NAME}")
    player.add_key("scriptingDefineSymbols", f"    {PLATFORM}: dUI_TextMeshPro")
    # Assemblies with their own definition do not read Assets/csc.rsp, and they are compiled before any script can run.
    player.add_key("additionalCompilerArguments", f"    {PLATFORM}:\n    - -langversion:preview")
    player.add_key("scriptingBackend", f"    {PLATFORM}: 1")
    player.add_key("il2cppCompilerConfiguration", f"    {PLATFORM}: 1")
    player.add_key("managedStrippingLevel", f"    {PLATFORM}: 1")
    player.add_key("mobileMTRendering", f"    {PLATFORM}: 1")
    player.save()
    counts["settings files"] += 1


def convert_settings(root):
    convert_player_settings(root)
    for name, edits in {
        "GraphicsSettings.asset": [("\n  serializedVersion: 16\n", "\n  serializedVersion: 13\n")],
        "QualitySettings.asset": [("\n  - serializedVersion: 5\n", "\n  - serializedVersion: 3\n")],
        "TagManager.asset": [("\n  serializedVersion: 3\n", "\n  serializedVersion: 2\n")],
        # OpenHarmony falls back to Unity audio when MajAudio cannot start; the other platforms play through BASS and turn it off.
        # The low-latency output of HarmonyOS accepts only 48 kHz; any other rate falls back to the slower mixer.
        "AudioManager.asset": [
            ("\n  m_DisableAudio: 1\n", "\n  m_DisableAudio: 0\n"),
            ("\n  m_SampleRate: 44100\n", "\n  m_SampleRate: 48000\n"),
        ],
    }.items():
        settings = Settings(root, name)
        for old, new in edits:
            if old not in settings.text and new in settings.text:
                continue
            settings.replace(old, new)
            settings.save()
            counts["settings files"] += 1
    for name in REMOVED_SETTINGS:
        (root / "ProjectSettings" / name).unlink(missing_ok=True)
    (root / "ProjectSettings" / "ProjectVersion.txt").write_text(
        f"m_EditorVersion: {EDITOR_VERSION}\nm_EditorVersionWithRevision: {EDITOR_VERSION} ({EDITOR_REVISION})\n")


def main():
    if len(sys.argv) != 2:
        fail("usage: convert_project.py COPY")
    root = Path(sys.argv[1]).resolve()
    if not (root / MARKER).is_file():
        fail(f"{root} is not a copy made by prepare_project.py")
    manifest = (TOOLS / "manifest.json").read_text(encoding="utf-8")
    json.loads(manifest)
    (root / "Packages" / "manifest.json").write_text(manifest, encoding="utf-8")
    check_libraries(root)
    remove_assets(root)
    enable_libraries(root)
    patch_asmdefs(root)
    add_format_usage_alias(root)
    convert_settings(root)
    convert_assets(root)
    for name, count in sorted(counts.items()):
        print(f"  {name}: {count}")


if __name__ == "__main__":
    main()
