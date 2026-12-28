# OpenHarmony builds with the Tuanjie editor

The project belongs to Unity **6000.3.17f1**, which cannot build for OpenHarmony. Tuanjie **1.11.4**
(`2022.3.62t21`) can, but it reads the older Unity 2022.3 formats. These scripts therefore build in a disposable
copy of the project and leave the repository unchanged. Never open the repository itself in Tuanjie, and never
commit files from the copy.

| File | Purpose |
| --- | --- |
| `prepare_project.py` | Creates or updates the copy, then runs the converter |
| `convert_project.py` | Converts the copy: packages, settings, importers, serialized assets |
| `manifest.json` | Packages of the copy |
| `build_sqlite.sh` | Builds the SQLite library that `com.gilzoide.sqlite-net` does not ship for OpenHarmony |
| `SQLite/` | Importer settings that `build_sqlite.sh` installs beside the library; the converter uses them for FFmpeg, MajAudio and libcurl too |

The Python scripts run on Windows, macOS and Linux and need Git and Python 3.8 or later. `build_sqlite.sh` needs bash on
macOS or Linux, but its result is committed, so a normal build does not run it. The same applies to `libMajAudio.so`, the
audio engine in `Assets/Plugins/OpenHarmony/MajAudio`, which `Tools/Native/MajAudio/build.py --ohos` builds. The converter
stops if any required native library is missing or is not built for arm64.

The committed `libcurl.so` comes from [libcurl-unity](https://github.com/TeamMajdata/libcurl-unity)
(revision `45165e2`). To replace it, follow that repository's OpenHarmony instructions, run
`./scripts/build-openharmony.sh` and copy both `libcurl.so` and `ThirdPartyNotices.txt` from
`output/OpenHarmony/arm64-v8a/` to `Assets/Plugins/MajdataPlay/Net/Curl/Plugins/OpenHarmony/arm64-v8a/`.
Keep the existing `.meta` files. Run `python -B Tools/Tests/Modules/CurlAbiValidation/test_openharmony.py`
from the project root to check the library and importer in isolation.

## Requirements

- Tuanjie `2022.3.62t21` with the OpenHarmony module, and an activated license.
- DevEco Studio 26.0.0 or 26.0.1. The engine compiles against the installed SDK, may warn that 26.0.1 is newer than
  it supports, and the package runs on API 13 or later.
- Node.js 24.14.1 or later; the engine stops the build with an older one. The build uses the copy inside DevEco
  Studio unless another one is given.
- A JDK with `bin/java` and `bin/javac`, version 17 or later; the default is the one inside DevEco Studio.
- Network access: each build runs `ohpm install`. The engine's build tool also writes npm registries to `~/.npmrc`;
  set `NPM_CONFIG_USERCONFIG` to another file for the build to keep yours unchanged.
- All submodules, with Git LFS installed: `git submodule update --init --recursive`. The FFmpeg libraries are LFS objects;
  the converter stops when they are missing or are still pointers.

## Build

```bash
# After every change of the repository. The path may contain only letters, digits, '.', '_' and '-'.
python3 Tools/Tuanjie/prepare_project.py "$HOME/MajdataPlay-Tuanjie"

"$TUANJIE/Tuanjie.app/Contents/MacOS/Tuanjie" -batchmode -quit -nographics \
  -projectPath "$HOME/MajdataPlay-Tuanjie" -buildTarget OpenHarmony \
  -executeMethod MajdataPlay.Editor.OpenHarmonyBuild.Build \
  -outputPath "$HOME/MajdataPlay-Tuanjie/Builds/MajdataPlay.hap" -graphicsApi gles3 -development -logFile -
```

On Windows, use a short path for the copy, because package paths can exceed the limit of 260 characters. The editor is
not a console program, so PowerShell must be told to wait for it:

```powershell
py -3 Tools\Tuanjie\prepare_project.py C:\MajTuanjie

$tuanjie = 'C:\Program Files\Tuanjie\Hub\Editor\2022.3.62t21\Editor\Tuanjie.exe'   # Adjust to your installation
$process = Start-Process $tuanjie -Wait -PassThru -ArgumentList '-batchmode -quit -nographics -projectPath C:\MajTuanjie -buildTarget OpenHarmony -executeMethod MajdataPlay.Editor.OpenHarmonyBuild.Build -outputPath C:\MajTuanjie\Builds\MajdataPlay.hap -development -logFile C:\MajTuanjie\build.log'
$process.ExitCode
```

`-buildTarget OpenHarmony` is required: the build class exists only while OpenHarmony is the active target.

| Argument | Environment | Meaning |
| --- | --- | --- |
| `-outputPath PATH` | `OHOS_OUTPUT_PATH` | `.hap` file, or a directory with `-exportProject` |
| `-exportProject` | | Exports a DevEco Studio project instead of a package |
| `-development` | | Development player; the default is a release player |
| `-graphicsApi LIST` | `OHOS_GRAPHICS_API` | `gles3`, `vulkan` or both in order; the default is `vulkan,gles3` |
| `-devEcoPath PATH` | `DEVECO_HOME` | `DevEco-Studio.app`, searched in the `Applications` directories; on Windows the installation directory, by default `C:\Program Files\Huawei\DevEco Studio` |
| `-sdkPath PATH` | `OHOS_SDK` | Directory that contains `native` and `toolchains` |
| `-jdkPath PATH` | `OHOS_JDK` | JDK root |
| `-nodePath PATH` | `OHOS_NODE` | Directory that contains `bin/node` |
| `-compatibleSdkVersion V` | `OHOS_COMPATIBLE_SDK_VERSION` | Oldest supported system; the default is `5.0.1(13)` |
| `-buildVersion V` | `OHOS_BUILD_VERSION` | Version name |
| `-versionCode N` | `OHOS_VERSION_CODE` | Version code; the default is the Android one |

Only an exported project targets phones, tablets and 2-in-1 devices by name. A direct package declares the device types
of `Assets/Plugins/OpenHarmony/module.json5`, which are `default` and `tablet`.

Exit codes: 0 success, 100 exception, 101 failed, 102 cancelled, 103 unknown result, 110 invalid argument.

### Signing

Without `OHOS_KEYSTORE` the engine signs with its public development certificate, which HarmonyOS devices may refuse.
To sign the package, set `OHOS_KEYSTORE`, `OHOS_KEYSTORE_PASSWORD`, `OHOS_KEY_ALIAS`, `OHOS_KEY_PASSWORD`,
`OHOS_PROFILE` (`.p7b`) and `OHOS_CERTIFICATE` (`.cer`). They are environment variables only, because the editor logs
its command line. Otherwise export the project and let DevEco Studio sign it automatically.

The bundle name `net.majdata.majdataplay` is set by `convert_project.py`. It must stay equal to the package name of
the Android build and to the directory name in `MajEnv`, because the system gives each application the directory
`Download/<bundle name>`.

## Run and debug

`hdc` is in `sdk/default/openharmony/toolchains` of DevEco Studio:

```bash
hdc list targets
hdc install -r MajdataPlay.hap
hdc shell aa start -a TuanjiePlayerAbility -b net.majdata.majdataplay
hdc hilog
```

Finished recordings move to the gallery, which shows them in the album `MajdataPlay`, the name of the application. The system
asks before every save, because saving without a question needs the restricted permission `WRITE_IMAGEVIDEO`. A recording that
is declined or cannot be saved stays in `RecordOutputs`.

`RecordOutputs`, the charts, the skins and the settings are in the shared directory `Download/<bundle name>` when the game may
write there.
Tablets and 2-in-1 devices ask for the permission `READ_WRITE_DOWNLOAD_DIRECTORY`. Phones do not offer it, so there the
player ability obtains the directory through the download mode of the system file picker, usually without a dialog. Either
grant takes effect at the next start at the latest; without one, the files stay in the private directory of the application.

Opening a `.zip` or `.adx` file in another application, such as the file manager, imports its charts. `module.json5` declares
both types, and `utd.json5` introduces `.adx` to the system, which does not know it. The ability copies the file to the cache,
because the access ends with the process, and the game deletes the copy after the import.

A long press on the application icon offers the shortcuts "Import archive" and "Import folder", as on Android. Devices without
the system capability `FolderSelection` show a message for the second one.

The engine copies no resources from `Assets/Plugins/OpenHarmony`, so `OpenHarmonyEntryResources` copies `EntryResources~` into
the entry module of the generated project. The icons there are `file-archive` and `folder-input` of [Lucide](https://lucide.dev),
rendered in `#3D7EFF` at 120 px on 256 px; their license is `Assets/Sprites/UI/Icon/Lucide icons/LICENSE.txt`.

The screen stays on while the game is in front. The game also asks for the refresh rate of its frame limit through a native
VSync connection, because the system lowers the request of the engine to 60 Hz a few seconds after the last touch. This needs
HarmonyOS with API version 20 or later; older systems keep their own behavior.

The swipe from the left or right edge that goes back is off in the game, so that it cannot take a touch away. The swipe from
the bottom that leaves the game still works.

The engine passes the time of touches in milliseconds where the input system expects seconds. `ScaledTouchTime` corrects this,
so that the judgment uses the time of the contact and not the frame that reads it.

`TouchTimingDiagnostics` in `Logs/MajPlayRuntime.log` lists the time of each press and its age when the game sampled it. A
press that touches no zone is marked with `!` and its screen position.

## What the converter changes

- Removes tests, Android graphics states and the TextMesh Pro shader graphs, which need Unity 6 or missing packages.
- Adds `OpenHarmony` to the assembly definitions of SkiaSharp and FFmpeg, and enables `libcurl.so`, `libMajAudio.so` and the FFmpeg
  libraries of `Native/OpenHarmony/arm64-v8a` for it. The repository cannot contain the name, because Unity 6 rejects
  unknown platforms.
- Lowers the versions of the player, graphics, quality and tag settings, and adds the OpenHarmony entries.
- Enables Unity audio, which plays the sound when the MajAudio engine cannot start. The other platforms disable it.
- Mixes Unity audio at 48 kHz, the only rate that the low-latency output of HarmonyOS accepts.
- Rewrites the importer settings of native plugins (`PluginImporter` 3 to 2) and SVG files.
- Lowers the object versions that Tuanjie would mistake for its own newer formats, such as Mesh and Texture2D.
- Adds the TextMesh Pro 3.0 fields `m_enableWordWrapping` and `m_enableKerning` next to the renamed ones.
- Adds an alias for `GraphicsFormatUsage`, which the FFmpeg plugin uses.

An unexpected format stops the converter. After a Unity upgrade, check the new format before changing a version there.
The copy contains every asset of the repository, including the ones that must not leave this machine.
