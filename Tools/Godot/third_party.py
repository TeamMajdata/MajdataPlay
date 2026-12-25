"""Collect third-party notices from local files and find shipped libraries that have none."""

from dataclasses import dataclass
from fnmatch import fnmatchcase
import json
import os
from pathlib import Path, PurePosixPath
import struct
import subprocess
import tempfile
from zipfile import ZipFile


REPO = Path(__file__).resolve().parents[2]
PROJECT = REPO / "Godot"
GAPS = "KNOWN-GAPS.txt"
REPOSITORY = (
    "LICENSE", "README.md", "Tools/Godot/Licenses/curl/COPYING", "Assets/Plugins/HidSharp/License.txt",
    "Assets/Plugins/HidSharp/NOTICE.txt", "Assets/Plugins/ManagedBass/LICENSE.md", "Assets/Plugins/MajRadar/LICENSE",
    "Assets/Plugins/MajdataPlay/FFmpeg/LICENSE", "Assets/Plugins/MajdataPlay/FFmpeg/AutoGen/LICENSE.md",
    "Assets/Sprites/UI/Icon/Lucide icons/LICENSE.txt", "ThirdParty/UniTask/LICENSE",
    "Assets/Fonts/General/NotoSansSymbols2/OFL.txt", "Assets/TextMesh Pro/Fonts/LiberationSans - OFL.txt",
    "ThirdParty/SkiaForUnity/LICENSE", "ThirdParty/SkiaForUnity/THIRD-PARTY-NOTICES",
    "Assets/Packages/TeamMajdata.MajdataNet.Client.1.0.0/LICENSE",
    # These packages declare their license, authors and copyright only in the manifest.
    "Assets/Packages/DiscordRichPresence.1.2.1.24/DiscordRichPresence.nuspec",
    "Assets/Packages/Lingfeng-bbben.MajSimai.3.0.1/Lingfeng-bbben.MajSimai.nuspec",
    "Assets/Packages/Microsoft.Extensions.Primitives.3.0.3/Microsoft.Extensions.Primitives.nuspec",
    "Assets/Packages/QRCoder.1.7.0/QRCoder.nuspec", "Assets/Packages/Semver.3.0.0/Semver.nuspec",
    "Assets/Packages/WebSocketSharp-netstandard.1.0.1/WebSocketSharp-netstandard.nuspec",
)
PACKAGES = {
    "Newtonsoft.Json": "LICENSE.md",
    "SQLite": "LICENSE.txt",
    "sqlite-net-base": "LICENSE.txt",
    "SQLitePCLRaw.bundle_e_sqlite3": "sqlitepclraw.bundle_e_sqlite3.nuspec",
    "SQLitePCLRaw.config.e_sqlite3": "sqlitepclraw.config.e_sqlite3.nuspec",
    "SQLitePCLRaw.core": "sqlitepclraw.core.nuspec",
    "SQLitePCLRaw.provider.e_sqlite3": "sqlitepclraw.provider.e_sqlite3.nuspec",
    "Nito.AsyncEx.Coordination": "nito.asyncex.coordination.nuspec",
    "Nito.AsyncEx.Tasks": "nito.asyncex.tasks.nuspec",
    "Nito.Collections.Deque": "nito.collections.deque.nuspec",
    "Nito.Disposables": "nito.disposables.nuspec",
}
MIT_GAP = "The package manifest declares MIT, but no license text with its copyright notice is stored locally."
BASS_GAP = "The library is stored without the license text of its vendor, un4seen developments."


@dataclass(frozen=True)
class Component:
    """Shipped files with a common origin, the notices they need and the reason when one is not available.

    A component without files is linked into the library of another component.
    """

    name: str
    files: tuple
    texts: tuple = ()
    gap: str = ""

    def owns(self, filename):
        """Return whether a shipped file belongs to this component."""
        return any(fnmatchcase(filename, pattern) for pattern in self.files)

    def is_covered(self, staged):
        """Return whether every notice of this component is in the staged license folder."""
        return bool(self.texts) and all(any(fnmatchcase(path, text) for path in staged) for text in self.texts)


# The first match wins, so named packages precede the .NET runtime.
COMPONENTS = (
    Component("MajdataPlay", ("MajdataPlay.dll", "MajdataPlay.Threading.dll", "MajdataPlay.Platform.Android.Runtime.dll",
                              "UnityEngine.CoreModule.dll", "UnityEngine.AndroidJNIModule.dll", "libmajdata_android.so",
                              "libMajBassCapture.so"), ("LICENSE",)),
    Component("Godot Engine", ("MajdataPlay", "MajdataPlay.exe", "MajdataPlay.console.exe", "MajdataPlay.a", "MajdataPlay_aot*",
                               "GodotSharp.dll", "libgodot*", "libaccesskit*"),
              ("Godot Engine/LICENSE.txt", "Godot Engine/COPYRIGHT.txt")),
    Component("DiscordRPC", ("DiscordRPC.dll",), gap=MIT_GAP),
    Component("FFmpeg", ("*avcodec*", "*avdevice*", "*avfilter*", "*avformat*", "*avutil*", "*swresample*", "*swscale*",
                         "*FFmpegUnityBridge*"),
              ("*FFmpeg/*COPYING.GPLv3", "*FFmpeg/*COPYING.LGPLv2.1", "*FFmpeg/*x264.LICENSE.txt", "*FFmpeg/*x265.LICENSE.txt")),
    Component("libdrm", ("libdrm.so.*",), ("*FFmpeg/*/libdrm.copyright",)),
    Component("libva", ("libva.so.*",), ("*FFmpeg/*/libva.copyright",)),
    Component("libva-drm", ("libva-drm.so.*",), ("*FFmpeg/*/libva-drm.copyright",)),
    Component("FFmpeg.AutoGen", ("FFmpeg.AutoGen.dll",), ("Assets/Plugins/MajdataPlay/FFmpeg/AutoGen/LICENSE.md",)),
    Component("MajFFmpeg", ("MajFFmpeg.dll",), ("Assets/Plugins/MajdataPlay/FFmpeg/LICENSE",)),
    Component("HidSharp", ("HidSharp.dll",), ("Assets/Plugins/HidSharp/License.txt", "Assets/Plugins/HidSharp/NOTICE.txt")),
    Component("LLVM C++ runtime", ("libc++_shared.so",), ("*FFmpeg/*/compiler-runtime.LICENSE.txt",)),
    Component("MajOffset", ("MajOffset.dll",), gap="The package folder contains only the assembly."),
    Component("MajRadar", ("MajRadar.dll",), ("Assets/Plugins/MajRadar/LICENSE",)),
    Component("MajSimai", ("MajSimai.dll",), ("LICENSE", "Assets/Packages/Lingfeng-bbben.MajSimai.*.nuspec")),
    Component("MajdataNet.Client", ("MajdataNet.Client.dll",), ("Assets/Packages/TeamMajdata.MajdataNet.Client.*/LICENSE",)),
    Component("ManagedBass", ("ManagedBass.dll",), ("Assets/Plugins/ManagedBass/LICENSE.md",)),
    Component("Microsoft.Extensions.Primitives", ("Microsoft.Extensions.Primitives.dll",),
              ("Assets/Packages/Microsoft.Extensions.Primitives.*.nuspec", "Godot Engine/Texts/Apache-2.0.txt")),
    Component("Newtonsoft.Json", ("Newtonsoft.Json.dll",), ("NuGet/Newtonsoft.Json/LICENSE.md",)),
    Component("Nito.AsyncEx, Nito.Collections.Deque and Nito.Disposables", ("Nito.*.dll",), gap=MIT_GAP),
    Component("QRCoder", ("QRCoder.dll",), gap=MIT_GAP),
    Component("Semver", ("Semver.dll",), gap=MIT_GAP),
    Component("SQLite", ("libe_sqlite3.*", "e_sqlite3.*"), ("NuGet/SQLite/LICENSE.txt",)),
    Component("sqlite-net", ("SQLite-net.dll",), ("NuGet/sqlite-net-base/LICENSE.txt",)),
    Component("SQLitePCLRaw", ("SQLitePCLRaw.*.dll",),
              ("NuGet/SQLitePCLRaw.*/*.nuspec", "Godot Engine/Texts/Apache-2.0.txt")),
    Component("SkiaSharp", ("SkiaSharp.dll", "libSkiaSharp*"),
              ("ThirdParty/SkiaForUnity/LICENSE", "ThirdParty/SkiaForUnity/THIRD-PARTY-NOTICES")),
    Component("UniTask", ("UniTask.dll",), ("ThirdParty/UniTask/LICENSE",)),
    Component("websocket-sharp", ("websocket-sharp.dll",),
              gap="The package manifest only links to a license that is not stored locally."),
    Component("ZString", ("ZString.dll",), gap="The sources in Assets/Plugins/ZString have no license file."),
    Component("curl", ("libmajdata_curl.*", "libcurl.*"), ("Tools/Godot/Licenses/curl/COPYING",)),
    Component("OpenSSL 3.6.2 inside libcurl", (),
              gap="It is linked statically into the stored libcurl binaries, which have no OpenSSL notice beside them."),
    *(Component(name, (f"{name}.dll", f"lib{name}.*", name), (f"{name}.txt",), BASS_GAP)
      for name in ("bass", "bassmix", "bass_fx", "bassopus", "basswasapi", "bassasio", "bass_aac", "bass_ssl")),
    Component("MoltenVK", ("MoltenVK", "libMoltenVK.a"),
              gap="The macOS and iOS templates contain it, but the engine reports no copyright entry for it."),
    Component("AndroidX and Kotlin", ("classes*.dex", "DebugProbesKt.bin"),
              gap="The Android template contains them without license files."),
    Component(".NET", ("System.IO.Ports.dll", "libSystem.*", "libmono*", "libcoreclr*", "libclr*", "libhost*", "libmscor*",
                       "clr*.dll", "coreclr.dll", "host*.dll", "mscor*.dll", "msquic.dll", "createdump", "createdump.exe",
                       "System.IO.Compression.Native.dll", "Microsoft.DiaSymReader.Native.*.dll"),
              ("dotnet/LICENSE.txt", "dotnet/ThirdPartyNotices.txt")),
    Component("Alimama FangYuan", ("AlimamaFangYuanTiVF*",),
              gap="The font holds a copyright notice but names no license, and no license file is stored locally."),
    Component("GenJyuuGothicX", ("GenJyuuGothicX*",),
              ("Fonts/GenJyuuGothicX-Medium.ttf.txt", "Godot Engine/Texts/OFL-1.1.txt")),
    Component("Jua", ("Jua-Regular.ttf",), ("Fonts/Jua-Regular.ttf.txt", "Godot Engine/Texts/OFL-1.1.txt")),
    Component("Source Han Sans", ("SourceHanSans*",),
              ("Fonts/SourceHanSans-Medium.ttc.txt", "Godot Engine/Texts/OFL-1.1.txt")),
    Component("Rounded M+", ("rounded-x-mplus*",),
              gap="The font holds a copyright notice but names no license, and no license file is stored locally."),
    Component("Noto Sans Symbols 2", ("NotoSansSymbols2*",), ("Assets/Fonts/General/NotoSansSymbols2/OFL.txt",)),
    Component("Liberation Sans", ("LiberationSans*",), ("Assets/TextMesh Pro/Fonts/LiberationSans - OFL.txt",)),
)


def dotnet_root():
    """Return the folder of the .NET SDK that builds the player."""
    listing = subprocess.check_output(["dotnet", "--list-sdks"], text=True).splitlines()
    return Path(listing[-1].partition("[")[2].rstrip("]")).parent


def runtime_assemblies(root):
    """Return the assembly names of the .NET runtime, so that an unrelated System package is not mistaken for it."""
    return {path.name for path in (root / "shared/Microsoft.NETCore.App").glob("*/*.dll")}


def package_folders():
    """Map the restored NuGet packages of the player to their local folders."""
    assets = PROJECT / ".godot/mono/temp/obj/project.assets.json"
    if not assets.is_file():
        raise RuntimeError("Restore Godot/MajdataPlay.csproj before exporting. The notices come from its NuGet packages.")
    data = json.loads(assets.read_text(encoding="utf-8"))
    roots = [Path(folder) for folder in data["packageFolders"]]
    folders = {}
    for key, library in data["libraries"].items():
        if library["type"] == "package":
            folders[key.partition("/")[0]] = next(root / library["path"] for root in roots if (root / library["path"]).is_dir())
    return folders


def font_notice(path):
    """Read the copyright, trademark and license records that the author stored in a font."""
    data = path.read_bytes()
    start = struct.unpack_from(">I", data, 12)[0] if data[:4] == b"ttcf" else 0
    count = struct.unpack_from(">H", data, start + 4)[0]
    records = {}
    for index in range(count):
        tag, _, table, _ = struct.unpack_from(">4sIII", data, start + 12 + 16 * index)
        if tag != b"name":
            continue
        _, names, strings = struct.unpack_from(">HHH", data, table)
        for item in range(names):
            platform, _, language, name, length, offset = struct.unpack_from(">6H", data, table + 6 + 12 * item)
            if platform == 3 and language == 0x409 and name in (0, 7, 13, 14):
                raw = data[table + strings + offset:][:length]
                records[name] = raw.decode("utf-16-be")
    if 0 not in records:
        raise RuntimeError(f"No copyright record in {path}")
    return "\n\n".join(records[name] for name in sorted(records)) + "\n"


def fonts():
    """Return the fonts exported with the project."""
    return sorted(path for path in (PROJECT / "Assets").rglob("*") if path.suffix.lower() in (".ttf", ".ttc", ".otf"))


def write_engine_notices(engine, destination):
    """Ask the engine for its license, the notices of its libraries and the full texts they refer to."""
    script = REPO / "Tools/Godot/engine_licenses.gd"
    with tempfile.TemporaryDirectory() as project:
        command = [engine, "--headless", "--path", project, "--script", str(script), "--", str(destination.resolve())]
        subprocess.run(command, check=True, stdout=subprocess.DEVNULL, timeout=120)
    if not (destination / "Texts/Apache-2.0.txt").is_file():
        raise RuntimeError("The engine did not provide its license texts")


def stage_notices(destination, engine, copy):
    """Write every notice available on this computer below the license folder of a player.

    copy receives a repository file and its target, and rejects files that must not be shipped.
    """
    for name in REPOSITORY:
        copy(REPO / name, destination / name)
    folders = package_folders()
    for package, name in PACKAGES.items():
        target = destination / "NuGet" / package / name
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes((folders[package] / name).read_bytes())
    root = dotnet_root()
    (destination / "dotnet").mkdir(parents=True, exist_ok=True)
    for name in ("LICENSE.txt", "ThirdPartyNotices.txt"):
        (destination / "dotnet" / name).write_bytes((root / name).read_bytes())
    (destination / "Fonts").mkdir(exist_ok=True)
    for font in fonts():
        (destination / "Fonts" / (font.name + ".txt")).write_text(font_notice(font), encoding="utf-8")
    write_engine_notices(engine, destination / "Godot Engine")


def staged_paths(destination):
    """Return the relative paths of a license folder."""
    return {path.relative_to(destination).as_posix() for path in destination.rglob("*") if path.is_file()}


def known_gaps(staged):
    """Return the components whose missing notice is known and accepted for now."""
    return [item for item in COMPONENTS if item.gap and not item.is_covered(staged)]


def write_gaps(destination):
    """List the known gaps beside the notices, so that nobody takes the folder for complete."""
    lines = ["Third-party components without a complete local license notice.",
             "Add the original text before distributing a player that contains them.", ""]
    lines.extend(f"{item.name}: {item.gap}" for item in known_gaps(staged_paths(destination)))
    (destination / GAPS).write_text("\n".join(lines) + "\n", encoding="utf-8")


def is_binary(header):
    """Recognize PE, ELF, Mach-O, static library and DEX headers."""
    return header[:2] == b"MZ" or header[:8] == b"!<arch>\n" or header[:4] in (
        b"\x7fELF", b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe", b"\xca\xfe\xba\xbe", b"\xca\xfe\xba\xbf", b"dex\n")


def shipped_binaries(player):
    """Return the names of all libraries, assemblies and executables in an output folder or an archive."""
    if player.is_file():
        names = set()
        with ZipFile(player) as archive:
            for entry in archive.infolist():
                with archive.open(entry) as stream:
                    if is_binary(stream.read(8)):
                        names.add(PurePosixPath(entry.filename).name)
        return names
    names = set()
    for path in player.rglob("*"):
        if path.is_file() and not path.is_symlink():
            with path.open("rb") as stream:
                if is_binary(stream.read(8)):
                    names.add(path.name)
    return names


def find_unlicensed(names, staged, runtime):
    """Return a problem for each shipped file whose origin, notice or gap entry is unknown."""
    dotnet = next(item for item in COMPONENTS if item.name == ".NET")
    problems = []
    for name in sorted(names):
        owner = next((item for item in COMPONENTS if item.owns(name)), None)
        if owner is None and name in runtime:
            owner = dotnet
        if owner is None:
            problems.append(f"{name} belongs to no component in Tools/Godot/third_party.py")
            continue
        if not owner.gap and not owner.is_covered(staged):
            problems.append(f"{name} is shipped without the notices of {owner.name}")
    return problems


def check_notices(names, staged):
    """Reject a player with a library, assembly or font that has neither a notice nor a known gap."""
    names = set(names) | {path.name for path in fonts()}
    problems = find_unlicensed(names, staged, runtime_assemblies(dotnet_root()))
    if problems:
        raise RuntimeError("Incomplete third-party notices:\n" + "\n".join(problems))
