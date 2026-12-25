"""Export a local Godot player and stage the original runtime data using a narrow allowlist."""

import argparse
from contextlib import nullcontext
import hashlib
import json
from pathlib import Path
import os
import plistlib
import shutil
import subprocess
import struct
import sys
import tempfile
from urllib.request import urlopen
from zipfile import ZIP_DEFLATED, ZipFile

from android_template import stage_android_template
import third_party


REPO = Path(__file__).resolve().parents[2]
PROJECT = REPO / "Godot"
WORK = REPO / "Tools/Tests/Modules/GodotPlayerValidation/.work"
PLUGINS = REPO / "Assets/Plugins"
FFMPEG = PLUGINS / "MajdataPlay/FFmpeg/Native"
BASS = PLUGINS / "Un4seen.Bass"
CURL = PLUGINS / "MajdataPlay/Net/Curl/Plugins"
DESKTOP = {
    "macos": ("macOS", "MajdataPlay.app", "macOS", ("arm64", "x86_64")),
    "linux-x64": ("Linux x64", "MajdataPlay", "Linux", ("x86_64",)),
    "win-x64": ("Windows x64", "MajdataPlay.exe", "Windows", ("x86_64",)),
    "win-x86": ("Windows x86", "MajdataPlay.exe", "Windows", ("x86",)),
    "win-arm64": ("Windows ARM64", "MajdataPlay.exe", "Windows", ("arm64",)),
}
MOBILE = {
    "android": ("Android", "MajdataPlay.apk", "Android", ("arm64-v8a", "armeabi-v7a")),
    "ios": ("iOS", "MajdataPlay.ipa", "iOS", ("arm64",)),
}
LANGUAGES = ("en-US", "ja-JP", "zh-CN", "zh-TW")


def engine_command():
    """Return the Godot editor that exports the player."""
    return os.environ.get("GODOT", "godot")


def copy(source, target):
    """Copy a permitted runtime file, rejecting links, reserved resources and LFS pointers."""
    relative = source.relative_to(REPO)
    name = relative.as_posix().lower()
    if "xxlb" in name or "/voice/" in name or "/models/" in name or "/maicharts/" in name:
        raise ValueError(f"Not a runtime dependency: {relative}")
    if source.resolve() != source or not source.is_file():
        raise ValueError(f"Expected an original file at {relative}")
    with source.open("rb") as stream:
        if stream.read(42).startswith(b"version https://git-lfs.github.com/spec/"):
            raise ValueError(f"Unresolved Git LFS file at {relative}")
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(source, target)


def data_files():
    """Yield only source runtime files needed by the host, never a player library."""
    for lang in LANGUAGES:
        yield Path("Resources/Langs") / (lang + ".json")
    root = REPO / "Assets"
    media = root / "StreamingAssets"
    for movie in ("GameOver", "fullcombo", "allperfect"):
        yield Path("StreamingAssets/MovieBG") / (movie + ".webm")
    for source in sorted((media / "Skins/default").rglob("*.png")):
        yield source.relative_to(root)
    for source in sorted((media / "SFX").iterdir()):
        if source.suffix.lower() in (".wav", ".mp3", ".ogg", ".opus"):
            yield source.relative_to(root)


def resource_manifest(files, version=2):
    """Serialize only the files actually allowed in this player using MajdataPlay's V2 schema."""
    return json.dumps({"version": version, "algorithm": "SHA-256", "files": files},
                      ensure_ascii=False, separators=(",", ":")).encode("utf-8")


def mobile_manifests(hashes):
    """Restrict the original upgrade manifests to streaming files shipped with this build."""
    prefix = "Assets/StreamingAssets/"
    streaming = {path.removeprefix(prefix): value for path, value in hashes.items() if path.startswith(prefix)}
    folder = REPO / "Assets/Resources/ResourceUpdate"
    previous = json.loads((folder / "V1ResourceHashes.json").read_text(encoding="utf-8-sig"))
    changed = json.loads((folder / "V1ToV2Diff.json").read_text(encoding="utf-8-sig"))
    v1 = {key: value for key, value in previous["files"].items() if key in streaming}
    changed["files"] = [path for path in changed["files"] if path in streaming]
    yield "V1ResourceHashes.json", resource_manifest(v1, version=1)
    yield "V2ResourceHashes.json", resource_manifest(streaming)
    yield "V1ToV2Diff.json", json.dumps(changed, ensure_ascii=False, separators=(",", ":")).encode("utf-8")


def mobile_pack(path, platform):
    """Collect the existing localized text, skin and sound files into one PCK entry.

    Return the relative paths of the staged license files.
    """
    identity = hashlib.sha256()
    hashes = {}
    with ZipFile(path, "x", compression=ZIP_DEFLATED) as archive:
        for name in data_files():
            relative = (Path("Assets") / name).as_posix()
            source = REPO / relative
            if source.resolve() != source or "xxlb" in relative.lower():
                raise ValueError(f"Disallowed resource path: {relative}")
            data = source.read_bytes()
            identity.update(relative.encode())
            digest = hashlib.sha256(data)
            identity.update(digest.digest())
            hashes[relative] = digest.hexdigest()
            archive.writestr(relative, data)
        # The outer index covers Godot's immutable cache. The player then applies its
        # own update policy to the extracted resources and user-managed skin.
        for name, data in mobile_manifests(hashes):
            relative = "Assets/Resources/ResourceUpdate/" + name
            identity.update(relative.encode())
            digest = hashlib.sha256(data)
            identity.update(digest.digest())
            hashes[relative] = digest.hexdigest()
            archive.writestr(relative, data)
        archive.writestr("ResourceUpdate/V2ResourceHashes.json", resource_manifest(hashes))
        archive.writestr("version", identity.hexdigest())
        with tempfile.TemporaryDirectory(dir=WORK) as temp:
            root = Path(temp)
            source_notices(root, mobile_output=path.parent)
            library = FFMPEG / platform
            for item in sorted(library.rglob("*")):
                if item.is_file() and item.suffix not in (".meta", ".so", ".a"):
                    copy(item, root / "FFmpeg" / item.relative_to(library))
            third_party.write_gaps(root)
            staged = third_party.staged_paths(root)
            for name in sorted(staged):
                archive.write(root / name, "Licenses/" + name)
    return staged


def source_notices(destination, mobile_output=None):
    """Keep upstream notices and a source pointer beside this in-checkout test build."""
    third_party.stage_notices(destination, engine_command(), copy)
    anchor = mobile_output if mobile_output is not None else destination
    origin = "the directory containing the exported APK or Xcode project" if mobile_output is not None else "this file"
    source = os.path.relpath(REPO, anchor)
    (destination / "SOURCE.txt").write_text(
        "MajdataPlay local verification build. Source code is licensed under GPLv3.\n"
        f"The complete corresponding checkout for this build is at {source} relative to {origin}.\n"
        "Keep the source, submodule revisions and all license notices with this build.\n"
        "For distribution, publish the complete corresponding source including local changes.\n"
        "The original project mascot and voices are excluded. Third-party licenses still apply.\n",
        encoding="utf-8")


# The Unity checkout supplies all x64 files and the two x86 format add-ons.
# Only the missing architectures use these pinned binary SDK archives.
BASS_SDK = {
    "basswasapi24.zip": "74b754a925feded1ddd6b8b7b1a37bdc9b185e86abebdd46b1a7e0ff67815779",
    "bassasio14.zip": "54bfe2f051338bb016b4ca08f840b93e72ee7edfc9bf0245f08d7edc6c72f45d",
    "bass24.zip": "3a03ec9a33d0f4f9d167660da51c8bb1432e8977496995455ab137277d69636e",
    "bassmix24.zip": "9568899ac6977575f9db1d0520d25b58ca6048ad027bf7cf7aca54aa17bb530a",
    "bassopus24.zip": "fbf00bbc186acb7f9dcf9e0ea2ae0109741074082f2d4d3aa38c2d603942c7c7",
    "z/0/bass_fx24.zip": "a4baf602865941963127acb15ed12627d108189f99c2757970432ae7da0366cd",
    "bass24-arm64.zip": "5fb2489b45b615d7732fa6283011024fb09df6906a3819ea3a52b7b67dd4250c",
    "z/0/bass_fx24-arm64.zip": "40ed87b44f409560d56b4673eedf0b9ec4b3d43046a10232d3c045f9b363f567",
}


def bass_archive(relative):
    """Return one verified Windows SDK archive from the official vendor or the local cache."""
    cache = Path(os.environ.get("MAJDATA_BASS_ARCHIVES", WORK / "bass-archives"))
    cache.mkdir(parents=True, exist_ok=True)
    file = cache / Path(relative).name
    if not file.exists():
        with urlopen("https://www.un4seen.com/files/" + relative, timeout=60) as response:
            data = response.read()
        if hashlib.sha256(data).hexdigest() != BASS_SDK[relative]:
            raise RuntimeError(f"Unexpected BASS SDK version: {relative}")
        file.write_bytes(data)
    if hashlib.sha256(file.read_bytes()).hexdigest() != BASS_SDK[relative]:
        raise RuntimeError(f"Invalid BASS SDK archive: {file}")
    return ZipFile(file)


def check_windows_binary(path, architecture):
    """Verify the PE machine field before accepting a native DLL or player."""
    machine = {"x86": 0x14C, "x86_64": 0x8664, "arm64": 0xAA64}[architecture]
    with path.open("rb") as stream:
        stream.seek(60)
        stream.seek(struct.unpack("<I", stream.read(4))[0])
        signature, value = struct.unpack("<4sH", stream.read(6))
    if signature != b"PE\0\0" or value != machine:
        raise ValueError(f"Wrong architecture for {architecture}: {path}")


def windows_bass(plugins, arch, notices):
    """Use the original BASS plug-ins where available, with vendor builds for the other CPUs."""
    folder = plugins / "Un4seen.Bass/Windows"
    source = BASS / "Windows"
    if arch == "x86_64":
        for name in ("bass.dll", "bass_fx.dll", "bassmix.dll", "basswasapi.dll", "bassasio.dll",
                     "x64/bassopus.dll", "x64/bass_aac.dll"):
            copy(source / name, folder / name)
    else:
        target = folder / arch
        target.mkdir(parents=True)
        providers = ["bass", "bassmix", "bass_fx", "bassopus", "basswasapi"]
        if arch == "x86":
            providers.append("bassasio")
        for name in providers:
            archive = ("z/0/" if name == "bass_fx" else "") + name + ("14.zip" if name == "bassasio" else "24.zip")
            with bass_archive(archive) as package:
                (notices / (name + ".txt")).write_bytes(package.read(name + ".txt"))
                if arch == "x86" and name != "bassopus":
                    (target / (name + ".dll")).write_bytes(package.read(name + ".dll"))
        if arch == "x86":
            for name in ("bassopus.dll", "bass_aac.dll"):
                copy(source / arch / name, target / name)
        else:
            for name in providers:
                archive = "z/0/bass_fx24-arm64.zip" if name == "bass_fx" else "bass24-arm64.zip"
                with bass_archive(archive) as package:
                    filename = name + ".dll"
                    (target / filename).write_bytes(package.read("arm64/" + filename))


def check_bindings(assembly, platform):
    """Reject cross-builds that silently picked native entry libraries from the host."""
    libraries = {"macOS": b"libavcodec.63.dylib", "Linux": b"libavcodec.so.63",
                 "Windows": b"avcodec-63", "Android": b"avcodec", "iOS": b"__Internal"}
    data = assembly.read_bytes()
    if libraries[platform] + b"\0" not in data:
        raise RuntimeError(f"{assembly} has no {platform} FFmpeg imports")
    for name in ("macOS", "Linux", "Windows"):
        if name != platform and libraries[name] + b"\0" in data:
            raise RuntimeError(f"{assembly} contains {name} FFmpeg imports instead of {platform}")


def ios_framework(source, destination):
    """Embed just the original arm64 device binary and its plist, excluding Unity import metadata."""
    target = destination / source.name
    target.mkdir(parents=True)
    binary = source / source.stem
    architectures = subprocess.check_output(["lipo", "-archs", binary], text=True).split()
    if "arm64" not in architectures:
        raise RuntimeError(f"Missing iOS arm64 slice in {binary}")
    if len(architectures) > 1:
        subprocess.run(["lipo", binary, "-thin", "arm64", "-output", target / source.stem], check=True)
    else:
        copy(binary, target / source.stem)
    info = plistlib.loads((source / "Info.plist").read_bytes())
    if info["CFBundleSupportedPlatforms"] != ["iPhoneOS"]:
        # The checked-in SkiaSharp device binary retains a simulator packaging plist.
        build = subprocess.check_output(["xcrun", "vtool", "-arch", "arm64", "-show-build", binary], text=True)
        if "LC_VERSION_MIN_IPHONEOS" not in build and "platform IOS\n" not in build:
            raise RuntimeError(f"{binary} was not built for an iOS device")
        info["CFBundleSupportedPlatforms"] = ["iPhoneOS"]
        info["DTPlatformName"] = "iphoneos"
        info["DTSDKName"] = "iphoneos" + info["DTPlatformVersion"]
    (target / "Info.plist").write_bytes(plistlib.dumps(info))
    return target


def ios_libraries(release):
    """Return the assemblies and static libraries that NativeAOT links into the iOS framework."""
    configuration = "ExportRelease" if release else "ExportDebug"
    manifest = PROJECT / ".godot/mono/temp/bin" / configuration / "ios-arm64/MajdataPlay.deps.json"
    names = {path.name for path in (FFMPEG / "iOS").glob("*.a")} | {path.name for path in (CURL / "iOS").glob("*.a")}
    for target in json.loads(manifest.read_text(encoding="utf-8"))["targets"].values():
        for library in target.values():
            for kind in ("runtime", "native"):
                names.update(Path(name).name for name in library.get(kind, ()))
    return names


def stage_ios(output):
    """Prepare the generated device project without a signing identity or a provisioning profile."""
    project = output / "MajdataPlay.xcodeproj"
    file = project / "project.pbxproj"
    # Godot requires a team field but writes it as an unquoted OpenStep identifier.
    text = file.read_text(encoding="utf-8").replace(
        '= $(MAJDATA_DEVELOPMENT_TEAM);', '= "$(MAJDATA_DEVELOPMENT_TEAM)";')
    data = subprocess.check_output(["plutil", "-convert", "xml1", "-o", "-", "-"], input=text.encode())
    config = plistlib.loads(data)
    objects = config["objects"]
    group, = (item for item in objects.values() if item["isa"] == "PBXGroup" and item.get("name") == "Frameworks")
    embed, = (item for item in objects.values() if item["isa"] == "PBXCopyFilesBuildPhase"
              and item["dstSubfolderSpec"] == "10")
    link, = (item for item in objects.values() if item["isa"] == "PBXFrameworksBuildPhase")
    # NativeAOT already includes the RID-specific SQLite archive. Neither debug files nor XML
    # documentation from the publish directory are linker inputs for the native app.
    for key in link["files"].copy():
        path = objects[objects[key]["fileRef"]].get("path", "")
        if path.startswith("MajdataPlay/godot-publish-dotnet/") and path.endswith((".pdb", ".xml", "/e_sqlite3.a")):
            link["files"].remove(key)
    for item in objects.values():
        if item["isa"] == "XCBuildConfiguration" and "PRODUCT_NAME" in item["buildSettings"]:
            item["buildSettings"]["SUPPORTED_PLATFORMS"] = "iphoneos"
    native, = output.glob("MajdataPlay/dylibs/*/MajdataPlay_aot.xcframework/ios-arm64/MajdataPlay.framework/MajdataPlay")
    deps = subprocess.check_output(["otool", "-L", native], text=True)
    frameworks = list(sorted((BASS / "iOS").glob("*.xcframework/ios-arm64_armv7_armv7s/*.framework")))
    frameworks.append(REPO / "ThirdParty/SkiaForUnity/Library/ios/libSkiaSharp.framework")
    if {path.stem for path in frameworks} != {"bass", "bassmix", "bass_fx", "bassopus", "libSkiaSharp"}:
        raise RuntimeError("Expected the original BASS and SkiaSharp frameworks")
    for source in frameworks:
        if f"@rpath/{source.name}/{source.stem} " not in deps:
            raise RuntimeError(f"NativeAOT did not link {source.name}")
        framework = ios_framework(source, output / "MajNative")
        path = framework.relative_to(output).as_posix()
        ref = hashlib.sha256(path.encode()).hexdigest()[:24].upper()
        key = hashlib.sha256(("embed/" + path).encode()).hexdigest()[:24].upper()
        objects[ref] = {"isa": "PBXFileReference", "lastKnownFileType": "wrapper.framework",
                        "name": source.name, "path": path, "sourceTree": "SOURCE_ROOT"}
        objects[key] = {"isa": "PBXBuildFile", "fileRef": ref,
                        "settings": {"ATTRIBUTES": ["CodeSignOnCopy", "RemoveHeadersOnCopy"]}}
        group["children"].append(ref)
        embed["files"].append(key)
    # Register against the application's Godot delegate after its own +load creates the service list.
    # The corresponding file bridge and native inbox are linked to the NativeAOT framework.
    sources, = (item for item in objects.values() if item["isa"] == "PBXSourcesBuildPhase")
    service = "ChartService.mm"
    copy(REPO / "Tools/Native/GodotIOS" / service, output / service)
    ref = hashlib.sha256(service.encode()).hexdigest()[:24].upper()
    key = hashlib.sha256(("source/" + service).encode()).hexdigest()[:24].upper()
    objects[ref] = {"isa": "PBXFileReference", "lastKnownFileType": "sourcecode.cpp.objcpp",
                    "path": service, "sourceTree": "SOURCE_ROOT"}
    objects[key] = {"isa": "PBXBuildFile", "fileRef": ref}
    objects[objects[config["rootObject"]]["mainGroup"]]["children"].append(ref)
    sources["files"].append(key)
    resources, = (item for item in objects.values() if item["isa"] == "PBXResourcesBuildPhase")
    bundle = "Settings.bundle"
    for name in ("Root.plist", "Majnet.plist", "Custom.plist"):
        copy(PLUGINS / "iOS" / bundle / name, output / bundle / name)
    ref = hashlib.sha256(bundle.encode()).hexdigest()[:24].upper()
    key = hashlib.sha256(("resource/" + bundle).encode()).hexdigest()[:24].upper()
    objects[ref] = {"isa": "PBXFileReference", "lastKnownFileType": "wrapper.plug-in",
                    "path": bundle, "sourceTree": "SOURCE_ROOT"}
    objects[key] = {"isa": "PBXBuildFile", "fileRef": ref}
    objects[objects[config["rootObject"]]["mainGroup"]]["children"].append(ref)
    resources["files"].append(key)
    app_info = output / "MajdataPlay/MajdataPlay-Info.plist"
    info = plistlib.loads(app_info.read_bytes())
    info["UIFileSharingEnabled"] = True
    info["LSSupportsOpeningDocumentsInPlace"] = True
    info["UISupportsDocumentBrowser"] = True
    # Match iOSPostprocessBuild.UpdateInfoPlist using the exported app's actual identifier.
    bundle_id, = {item["buildSettings"]["PRODUCT_BUNDLE_IDENTIFIER"] for item in objects.values()
                  if "PRODUCT_BUNDLE_IDENTIFIER" in item.get("buildSettings", {})}
    adx = bundle_id + ".adx"
    for name, identifier in (("Zip Archive", "public.zip-archive"), ("ADX Package", adx)):
        info.setdefault("CFBundleDocumentTypes", []).append({
            "CFBundleTypeName": name, "CFBundleTypeRole": "Viewer",
            "LSHandlerRank": "Alternate", "LSItemContentTypes": [identifier],
        })
    info.setdefault("UTExportedTypeDeclarations", []).append({
        "UTTypeIdentifier": adx, "UTTypeDescription": "ADX Level Package",
        "UTTypeConformsTo": ["public.zip-archive"], "UTTypeTagSpecification": {"public.filename-extension": ["adx"]},
    })
    for key in ("NSCameraUsageDescription", "NSMicrophoneUsageDescription", "NSPhotoLibraryUsageDescription"):
        if info.get(key) == "":
            del info[key]
    app_info.write_bytes(plistlib.dumps(info))
    file.write_bytes(plistlib.dumps(config, sort_keys=False))
    subprocess.run(["xcodebuild", "-project", project, "-list"], check=True, stdout=subprocess.DEVNULL)
    return project


def stage(output, target):
    """Install the native media providers beside a newly exported application."""
    _, filename, platform, architectures = DESKTOP[target]
    player = output / filename
    if not player.exists() or not any(output.rglob("MajdataPlay.dll")):
        raise RuntimeError("The .NET export did not contain the player assembly")
    bindings = list(output.rglob("FFmpeg.AutoGen.dll"))
    if len(bindings) != len(architectures):
        raise RuntimeError("Missing or duplicate FFmpeg binding assembly")
    for assembly in bindings:
        check_bindings(assembly, platform)
    if platform == "macOS":
        data = player / "Contents/Resources/Majdata"
        plugins = player / "Contents/Frameworks"
    else:
        data = output / "Majdata"
        plugins = data / "Assets/Plugins"
    hashes = {}
    for relative in data_files():
        packaged = data / "Assets" / relative
        copy(REPO / "Assets" / relative, packaged)
        if relative.parts[0] == "StreamingAssets":
            name = relative.relative_to("StreamingAssets").as_posix()
            hashes[name] = hashlib.sha256(packaged.read_bytes()).hexdigest()
    manifest = data / "Assets/Resources/ResourceUpdate/V2ResourceHashes.json"
    manifest.parent.mkdir(parents=True, exist_ok=True)
    manifest.write_bytes(resource_manifest(hashes))
    notices = data / "Licenses"
    source_notices(notices)
    for arch in architectures:
        folder = FFMPEG / platform / arch
        for source in sorted(folder.iterdir()):
            if source.suffix == ".meta":
                continue
            relative = source.relative_to(PLUGINS)
            native = source.suffix.lower() in (".dylib", ".dll", ".so") or ".so." in source.name
            if native and platform == "macOS":
                if arch == architectures[0]:
                    inputs = [FFMPEG / platform / cpu / source.name for cpu in architectures]
                    subprocess.run(["lipo", "-create", *inputs, "-output", plugins / source.name], check=True)
            else:
                copy(source, (plugins if native else notices) / relative)
    if platform == "macOS":
        inputs = [CURL / platform / cpu / "libcurl.dylib" for cpu in architectures]
        subprocess.run(["lipo", "-create", *inputs, "-output", plugins / "libmajdata_curl.dylib"], check=True)
    elif target != "win-arm64":
        filename = "libcurl.dll" if platform == "Windows" else "libcurl.so"
        library = CURL / platform / architectures[0] / filename
        copy(library, plugins / library.relative_to(PLUGINS))
    if platform == "Windows":
        arch = architectures[0]
        windows_bass(plugins, arch, notices)
        check_windows_binary(player, arch)
        for library in plugins.rglob("*.dll"):
            check_windows_binary(library, arch)
    else:
        for source in sorted((BASS / platform).rglob("*")):
            if not source.is_file() or source.suffix not in (".so", ".dylib"):
                continue
            native_path = source.name if platform == "macOS" else source.relative_to(PLUGINS)
            copy(source, plugins / native_path)
    third_party.write_gaps(notices)
    third_party.check_notices(third_party.shipped_binaries(output), third_party.staged_paths(notices))
    if platform == "macOS" and sys.platform == "darwin":
        for library in plugins.rglob("*.dylib"):
            subprocess.run(["codesign", "--sign", "-", "--force", str(library)], check=True)
        subprocess.run(["codesign", "--sign", "-", "--force", "--preserve-metadata=entitlements,flags",
                        str(player)], check=True)
        subprocess.run(["codesign", "--verify", "--deep", "--strict", str(player)], check=True)
    return player


def check_android(apk):
    """Verify both Android ABIs and all runtime providers in the exported archive."""
    with ZipFile(apk) as archive:
        entries = set(archive.namelist())
        manifest = archive.read("AndroidManifest.xml")
        for tag in ("android.app.shortcuts", "android.intent.action.VIEW", "application/zip",
                    "net.majdata.majdataplay.MajdataShortcutActivity"):
            if tag.encode("utf-16-le") not in manifest and tag.encode() not in manifest:
                raise RuntimeError(f"Missing document handler in AndroidManifest.xml: {tag}")
        if "assets/Majdata.mobile" not in entries:
            raise RuntimeError("Missing mobile resource pack in the Android player")
        for abi, machine in (("arm64-v8a", 183), ("armeabi-v7a", 40)):
            names = {path.name for directory in (BASS / "Android", FFMPEG / "Android")
                     for path in (directory / abi).glob("*.so")}
            names.update({"libe_sqlite3.so", "libSkiaSharp.so", "libmonosgen-2.0.so",
                          "libgodot_android.so", "libmajdata_android.so", "libmajdata_curl.so", "libMajBassCapture.so"})
            for name in names:
                path = f"lib/{abi}/{name}"
                if path not in entries:
                    raise RuntimeError(f"Missing Android library {path}")
                with archive.open(path) as stream:
                    header = stream.read(20)
                if header[:4] != b"\x7fELF" or int.from_bytes(header[18:20], "little") != machine:
                    raise RuntimeError(f"Unexpected architecture for {path}")
    return apk


def export(target, release):
    """Run the Godot exporter and keep the temporary mobile media out of desktop builds."""
    mobile = target in MOBILE
    preset, filename, platform, _ = (MOBILE if mobile else DESKTOP)[target]
    WORK.mkdir(parents=True, exist_ok=True)
    output = Path(tempfile.mkdtemp(prefix=target + "-", dir=WORK))
    log = output / "export.log"
    engine = engine_command()
    command = [engine, "--path", str(PROJECT)]
    if sys.platform == "darwin":
        command.extend(["--rendering-method", "mobile", "--audio-driver", "Dummy"])
    else:
        command.append("--headless")
    command.extend(["--export-release" if release else "--export-debug", preset, str(output / filename)])
    pack = PROJECT / "Majdata.mobile"
    if mobile:
        temporary = output / pack.name
        staged = mobile_pack(temporary, platform)
        os.link(temporary, pack)
    try:
        template = stage_android_template(engine, PROJECT) if target == "android" else nullcontext()
        with template, log.open("wb") as stream:
            result = subprocess.run(command, stdout=stream, stderr=subprocess.STDOUT, timeout=1800)
    finally:
        if mobile:
            if pack.exists() and pack.samefile(temporary):
                pack.unlink()
            temporary.unlink()
    # Godot 4.8 can read its Android editor setting during CLI teardown after a successful export.
    shutdown = 'ERROR: EditorSettings not instantiated yet when getting setting "export/android/shutdown_adb_on_exit".'
    diagnostics = log.read_text(encoding="utf-8", errors="replace")
    if shutdown in diagnostics and diagnostics.rfind(shutdown) > diagnostics.rfind("[ DONE ]") >= 0:
        print(shutdown, file=sys.stderr)
        diagnostics = diagnostics[:diagnostics.rfind(shutdown)] + diagnostics[diagnostics.rfind(shutdown) + len(shutdown):]
    if result.returncode or "ERROR:" in diagnostics:
        raise RuntimeError(f"Godot export failed. See {log}")
    if target == "ios":
        project = stage_ios(output)
        third_party.check_notices(third_party.shipped_binaries(output) | ios_libraries(release), staged)
        print(project)
    elif target == "android":
        apk = check_android(output / filename)
        third_party.check_notices(third_party.shipped_binaries(apk), staged)
        print(apk)
    else:
        print(stage(output, target))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("target", choices=(*DESKTOP, *MOBILE))
    parser.add_argument("--release", action="store_true", help="Use the release export configuration")
    args = parser.parse_args()
    export(args.target, args.release)
