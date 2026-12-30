# macOS self-hosted build runners

The Android and Apple jobs use Unity **6000.3.17f1** installed on the Mac, and run
as `majplay-ci`. Both services may use the existing HTTP proxy
`http://127.0.0.1:10808`; configure it in their service environment, including
lowercase `http_proxy` and `https_proxy` for tools that require them.

## Runner instances

| Runner directory | Custom label | Build | Work directory |
| --- | --- | --- | --- |
| `~/actions-runner-android` | `majplay-android` | Android | `~/actions-runner-android/_work` |
| `~/actions-runner-apple` | `majplay-apple` | macOS | `~/actions-runner-apple/_work-macos` |
| `~/actions-runner-ios` | `majplay-ios` | iOS | `~/actions-runner-apple/_work` |

The OpenHarmony job uses a fourth runner on the same Mac. Its installation and
work directory are on the workspace volume.

| Runner directory | Custom label | Build | Work directory |
| --- | --- | --- | --- |
| `/Volumes/iSCSI-Storage/workspace/actions-runner-ohos` | `majplay-ohos` | OpenHarmony | `/Volumes/iSCSI-Storage/workspace/actions-runner-ohos/_work` |

All four runners register with `self-hosted`, `macOS`, and `ARM64` labels. The
Apple matrix maps its two targets to different custom labels, so Android, macOS
and iOS can run simultaneously on the Mac. Work directories must be distinct:
concurrent jobs must not share the runner's `_temp` or `_actions` directories.
The iOS runner deliberately inherits the former Apple work directory to preserve
absolute paths in its existing IL2CPP cache. The macOS checkout is moved once to
`_work-macos`; its Git objects and Library are retained.

## OpenHarmony CI

The `build-openharmony` job in [Build Project](../../.github/workflows/main.yml)
runs the curl, chart import, runner and ZIP checks. Pull requests to `main`
run just those checks on GitHub-hosted Ubuntu. Pushes to `dev`, `fastlane-ios`,
`test_workflow` and `github-ci` and manual branch runs in
`TeamMajdata/MajdataPlay` run the checks and build the HAP on the Mac.
Version tags skip OpenHarmony. Keep the build branches protected and restrict
runner access to trusted workflows. A label selects a machine and grants no
isolation.

Register the ARM64 runner as `majplay-ohos` with the same custom label and the
default `_work` directory. Run it under `majplay-ci` with its own launchd service.
Provision the [Tuanjie toolchain](../Tuanjie/README.md#requirements) and activate
Tuanjie **2022.3.62t21** for the service account. Verify access to the workspace,
Git LFS, the package registries and `ohpm` from that service. The editor needs
the OpenHarmony module. These paths can be overridden in the service environment.

| Variable | Default |
| --- | --- |
| `TUANJIE_EDITOR` | `/Applications/Tuanjie/Tuanjie.app/Contents/MacOS/Tuanjie` |
| `DEVECO_HOME` | `/Applications/DevEco-Studio.app` |

The Mac mini overrides both paths. Its editor and OpenHarmony module live in
`/Volumes/iSCSI-Storage/workspace/Editor/2022.3.62t21`, with the executable at
`Tuanjie.app/Contents/MacOS/Tuanjie` inside that directory. DevEco Studio lives
at `/Volumes/iSCSI-Storage/workspace/DevEco-Studio.app`. If the editor reports
`No valid Unity Editor license found`, activate Tuanjie for the runner account
and rerun the failed job. The OpenHarmony job never uses the Unity 6 license secrets.

The checkout lives at `projects/OpenHarmony` in the job workspace. After a
recursive checkout and `bash Tools/CI/fetch_ffmpeg_lfs.sh`, run
`bash Tools/CI/build_openharmony_runner.sh` from that checkout. It requires
`GITHUB_WORKSPACE` and `RUNNER_TEMP` and prepares the sibling project
`projects/Tuanjie-2022.3.62t21`. Keep its Library locally for incremental builds.
One build at a time uses the copy. Never open the Unity 6 checkout in Tuanjie.

The job clears custom signing variables and uses the engine development
signature, which a phone may reject. It validates the new HAP before replacing
`out/OpenHarmony/MajdataPlay.hap` in the job workspace. A failed build leaves
the last verified HAP in place. Inspect `out/OpenHarmony/editor.log` on the Mac
for editor errors. The project copy, caches and logs stay on the Mac.

The Mac wraps the verified HAP in a single ZIP with default DEFLATE compression.
Like Android, it reads `bundleVersion` from `ProjectSettings/ProjectSettings.asset`
and appends the Mac build date and the first seven characters of the commit SHA.
For example, `MajdataPlay-OpenHarmony-2.1.5-20261224-72f365c-nightly.arm64-v8a.zip`
contains one identically named `.hap` at the archive root. Extract it before
installation. Compression leaves the signed HAP unchanged.

Actions retains the `out-OpenHarmony` artifact for seven days. It stores the
release ZIP without recompressing it. Manual builds stop there. The Mac job
has read-only repository access and never publishes a release.

On a branch push, the shared Ubuntu `publish-nightly` job waits for the
Windows/Linux, Android, Apple and OpenHarmony jobs to succeed. It downloads
the artifacts and checks the OpenHarmony ZIP in `collected/out-OpenHarmony`
against the project version, commit, entry module and ARM64 libraries. A
failed check or an outdated branch head stops publication before the tag
moves. The [Nightly release](https://github.com/TeamMajdata/MajdataPlay/releases/tag/nightly)
contains the single ZIP alongside the other platforms. Its notes include
the development signature warning, ZIP checksum, source revision and license
links. The manual Nightly draft workflow also copies this ZIP.

## Git LFS

The MajFFmpeg submodule stores its native libraries in Git LFS. The workflow
fetches them with `Tools/CI/fetch_ffmpeg_lfs.sh` after checkout. GitHub-hosted
runners already have git-lfs; on the Mac runners the script adds Homebrew's bin
directory (`/opt/homebrew/bin` or `/usr/local/bin`) to `PATH` when it is not
already there, and installs git-lfs with Homebrew when it is missing. The
concurrent runners share one Homebrew installation, so a job that loses the
install race waits for the installation another runner started. To provision
the Mac before a build, run `brew install git-lfs` as the runner user.

## iOS signing in a LaunchDaemon

The iOS service must set `SessionCreate` to `true` in its launchd plist so
Xcode inherits a security audit session with a dynamic keychain search list.
Without it, certificate import can succeed while archive reports that no signing
identity exists. Signing in an SSH login does not validate the daemon session.
Apply this from an administrator terminal while the iOS runner is idle:

```bash
sudo /usr/bin/plutil -replace SessionCreate -bool true /Library/LaunchDaemons/actions.runner.majplay-ios.plist
sudo /bin/launchctl bootout system/actions.runner.majplay-ios
sudo /bin/launchctl bootstrap system /Library/LaunchDaemons/actions.runner.majplay-ios.plist
```

This changes the service session, retaining the `majplay-ci` account and the
existing runner identity, environment and storage validation launcher.

## One-time license directory setup

From an administrator account on the Mac:

```bash
sudo install -d -o majplay-ci -g staff -m 755 '/Library/Application Support/Unity'
```

The original activation failure occurred because Unity received a license
response but could not save `/Library/Application Support/Unity/Unity_lic.ulf`.
GameCI's macOS entrypoint attempts to create this directory with sudo; an
unprivileged runner cannot do so. Do not grant the runner passwordless sudo or
make the license directory world-writable.

`prepare_unity_license.py` serializes initial activation across both runner
services using a user-scoped file lock. It reuses a readable installed ULF, or
activates with `UNITY_SERIAL` (or the legacy serial decoded from `UNITY_LICENSE`),
`UNITY_EMAIL`, and `UNITY_PASSWORD` from repository secrets. Unity validates the
license entitlement on each build. Account credentials and activation logs are
never printed. The private activation log is kept at
`~/Library/Application Support/MajdataPlayCI/license-activation.log`; inspect it
locally if activation fails and do not upload it as a workflow artifact.

The Mac runners use the same GameCI CLI release as the hosted build action.
`build_macos_runner.sh` checks the official ARM64 archive against its pinned
SHA-256 before extraction. If the CLI's embedded signature fails verification,
the script ad-hoc signs the temporary executable and verifies it again. The
job directory is removed on exit. Update the archive digest with the CLI version.

The CLI uses `--skipActivation` after preparation. Jobs retain the
license rather than returning it while another runner is building. The machine's
license must be managed as a persistent activation, including returning it before
decommissioning the Mac. A license in another user's Unity Hub session alone is
not proof that the runner account can build. To renew an invalid/expired license,
stop builds, return or repair the old license through Unity, then run the workflow
again; the preparation step only checks ULF structure, not remote entitlement.

## Persistent checkouts and incremental builds

The runner workspaces contain separate checkouts at `projects/Android`,
`projects/iOS`, and `projects/StandaloneOSX`. Each path remains stable between
runs, so Git reuses repository objects and initialized submodules. The Android
checkout retains full history because its version code uses `git rev-list`.
The first run at each new path still downloads a checkout.

After checkout, `git clean -ffdx` removes stale job files except root `Library/`
and `Release/`. Cleaning after the new revision is checked out also removes
submodules deleted by that revision; cleaning before checkout leaves those
previously tracked directories in place and can load duplicate Unity assemblies.
Checkout uses `clean: false`, while its normal tracked-file reset still discards
previous CI modifications to tracked files. This is exclusively
for dedicated CI checkouts, not developers' working directories. Git metadata,
Unity's `Library/Bee`, Android's exported Gradle project and its caches, and
iOS's exported Xcode project and fixed DerivedData directory persist. Old `out/`
artifacts, signing files at the project root, and injected GameCI scripts are
removed. Changing platforms does not replace another target's Library. No remote
`actions/cache` restore/save is needed for these persistent self-hosted jobs.
The Android job also disables setup-java/setup-gradle remote caching and reuses
`~/.gradle` locally, including dependencies and the Gradle build cache enabled by
Fastlane. The Windows/Linux jobs run on ephemeral GitHub-hosted machines and
retain their separate Unity Library cache.

Unity's incremental build pipeline is enabled by default; retaining `Library/Bee`
and stable paths allows IL2CPP to reuse unchanged work. The iOS Unity export uses
`AcceptExternalModificationsToPlayer` (append mode), and Fastlane uses `clean: false`
and a fixed `Release/iOS/DerivedData`. Changes to Unity,
source, platform settings, generated Xcode projects or native toolchains may
invalidate portions of the cache; this does not guarantee a no-op rebuild.

Xcode's archive action recreates its intermediate directory even without an
explicit clean. `prepare_ios_cache.py` changes only the generated Unity IL2CPP
shell phase to put its artifacts in `Release/iOS/Il2CppBuildCache/<configuration>`
instead. The existing archive cache is moved there once, preserving compiled
objects and Bee state. The helper checks for the expected generated phase and
fails explicitly if a later Unity version changes its layout. This patch is
applied after each Unity export; no tracked Unity assets or installed Editor
files are patched. Repeated append exports can add the same build phase ID more
than once to a target. The helper keeps its first reference, preserving phase
order and references belonging to other targets, so Xcode does not create
duplicate archive tasks.

Before the Unity export, `prepare_ios_export.py` enables append mode only when
the previous `Unity-iPhone.xcodeproj/project.pbxproj` exists and is nonempty.
A fresh checkout or an empty export directory uses a normal initial export;
unconditionally requesting append would fail before Unity creates the project.
The archive also uses a fixed `Release/iOS/archive/MajdataPlay.xcarchive` path so
successive CI runs replace their previous archive instead of accumulating dated
archives in the runner account's Xcode Organizer directory.

The Android export can also contain Bee graphs copied from another disk or
workspace. `prepare_android_cache.py` checks the library output paths in each
native `bee.dag.json` before Gradle runs. A relocated graph invalidates only its
`il2cpp_cache`, leaving the exported project, symbols and Gradle caches intact.
This prevents IL2CPP from reporting a successful no-op against the old workspace
while the current export is missing its debug symbols. Matching paths, including
symlink aliases to the same workspace, retain their native caches.

Each iOS job imports signing certificates into a keychain in the runner temporary
directory, using an absolute path named for its run ID and attempt and a masked
random password. An absolute path avoids default keychain-directory resolution
in the runner service session. The certificate action removes its keychain in its
post-job step, including when a later build step fails. This avoids the fixed `signing_temp` name colliding on the next
job of a persistent runner. The user's login keychain is not deleted.

Run `python3 -B -m unittest discover -s Tools/Tests/Modules/MacRunnerValidation`
on the Mac for isolated licensing, cleanup and mobile export regression tests. Validate actual activation
and builds with `workflow_dispatch`; dispatches retain artifacts without
publishing nightly releases, Google Play uploads or TestFlight submissions.
Android AABs stay on the runner and are not uploaded as workflow artifacts; APK
and symbol uploads continue. Push builds can still submit the AAB to Google Play.

## TestFlight publication

The iOS exporter records the publisher's exempt-encryption declaration in the app's
Info.plist. Reassess it when the app's cryptography changes, including bundled libraries.
CI reads the signed IPA's plist and checks the bundle ID, version, build number and
boolean declaration before storing the artifact.

Branch pushes publish the verified IPA in a separate TestFlight job. Nightly artifacts
can publish independently. Retrying the TestFlight job resumes an existing build of the
same iOS version and build number. Testing notes show the commit message, seven-character
SHA, build number and time (UTC+8) on separate lines. For GitHub merge commits the PR title leads the notes.
CI assigns the external beta group and reads back its build and external state before submitting
for Beta Review. Apple permits one build per version in review at a time. When Apple rejects a
competing submission, the job retains the group assignment and can be rerun after review clears.

After each upload, even if external distribution fails, CI expires active MajdataPlay
iOS builds uploaded strictly more than 168 hours ago across all versions. The same
pass fills missing declarations for recent builds of the marketing version being published.

Android and iOS use the same Fastlane, Bundler and transitive gem versions from
`Tools/CI/Gemfile.lock`. Each runner reuses installed gems outside its Unity checkout.
