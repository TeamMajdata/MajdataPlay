# Godot player validation

Run the Python driver from the MajdataPlay checkout root after following [the Godot build instructions](../../../Godot/README.md). Use the complete checkout with its original charts, the .NET 10 SDK, Python 3.10 or newer and Godot 4.8 .NET. Set `GODOT` to the editor executable. The driver checks GDScript parsing first, runs each case in a new player process and writes a log per case under the ignored `.work/validation-*` directory.

```sh
export GODOT=godot
dotnet build Godot/MajdataPlay.csproj
"$GODOT" --path Godot --import
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case carousel option-pool transition fonts reverse-swipe
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case slow-queue hold-effects ring-classic ring-modern
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case online-media online-round
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case view-video mobile-cache
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case glass gaussian --renderer gl_compatibility
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case break-detail record-status record-failure
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --all
```

Run `python3 -B -m unittest discover -s Tools/Tests/Modules/GodotPlayerValidation` after changing the shipped libraries or `Tools/Godot/third_party.py`. It checks the license notices without starting the engine.

The default checks cover scene loading, search, preview, settings, import and a full round. Use `--headless` for the windowless subset or `--graphics` for the desktop rendering and software capture subset. `--all` combines these two groups. Use `--help` to list individual case names. Graphical checks use the mobile renderer by default, as the player does. Select `--renderer gl_compatibility` for the compatibility renderer. Allow time for full songs, course stages and the five-minute online heartbeat. Avoid concurrent exports or test suites in the same checkout. The mobile cases temporarily link a test pack into `Godot/`. The `failures` case makes the skin directory unreadable and requests a missing scene. It requires both error reports, a reopened curtain and delayed cover loading. The `edges` cases check the masks and bars that stay above every scene in wide, tall and default windows. Set `MAJDATA_TEST_CAPTURE` to an existing folder to keep the pictures of `gpu-edges`.

On macOS, graphical cases run from a background copy of the editor under `.work`. `background_app.m` blocks the activation that Godot performs at startup, which requires the Xcode command line tools. The windows stay in the screen corner and never take the focus. Pass `--foreground` to watch them.

To exercise the Vulkan frame timer on a supported desktop, set `MAJDATA_TEST_RENDERING_DRIVER=vulkan` and run `--case pacing gpu-runtime`. The pacing case toggles VSync off and on and checks the timer states for the active driver. It also detects a driver fallback when an explicit driver was requested. Run the same cases with the default backend to verify the overlay and the platform's normal selection.

## What the cases measure

| Area | Checks |
| --- | --- |
| Conversion | Load every converted scene. Compare scene names and enabled entries with the Unity source and build list. |
| Input and judgment | Drive existing charts through the normal keyboard and pointer paths. Verify a mixture of hits, misses, a slide, touches, holds and a break in MAJTITLE Easy 3. The break-detail case checks the late BREAK grade, result breakdown and saved score. At slow scroll speeds, verify all 39 notes enter the original pools and all four tested types can appear more than 2.2 seconds before their judgment times. Check shared touch groups with DYDY之歌 and exercise video playback with EX-AID. |
| Player flow | Select songs, reverse an active swipe, confirm and cancel searches, manage favorites, rescan the library, change settings, calibrate, enter practice, skip, retry, play a course and check the recorded results. |
| Rendering | Inspect original source transforms, font selection, auto-size limits, pool reuse, button animation, shader coverage, note masks, sensor meshes, render scale and viewport diagnostics. `skin` plays a round with a skin that contains a single image and checks that nothing is taken from the default skin. `skin-mipmaps` draws a checkerboard note and requires an even color, as does `carousel` with a cover. `skin-limit` exceeds the largest atlas and checks that the notes keep their size. The ring cases sample the original outline effect during a Classic judgment and check its absence in Modern mode. The glass and Gaussian blur cases verify the converted background panels and foreground ordering. `clip-glass` and `clip-none` overlap the two displays and check that nothing under Main_Display draws above the lower edge of Sub_Display. The transition test samples the shader in a separate viewport using an existing opaque UI texture. |
| Covers and text | `covers` checks songs without a cover, with an unreadable one and with a WebP file, as well as the disc shown while a cover is loading. `markup` checks titles with TextMeshPro tags and the width of their marquee. |
| Import | Import a folder, ZIP and ADX into temporary storage. Test startup and empty-library imports. Verify both mobile manifests, license copies, interrupted extraction, unfinished skin moves and recovery of missing and damaged cache files. Check that user modifications and deletions survive updates. |
| Network | A local HTTP server exercises the original client and the packaged libcurl binding on supported hosts. Verify login, metadata, cached and uncached media, recommendations, heartbeat, result upload, feedback and logout. No public account is needed. |
| Cabinet and preview | The C# harness uses second-player named pipes for button, sensor and LED traffic. The View tests exercise the local editor WebSocket and the original ViewManager. `view-video` switches from MAJTITLE to EX-AID, checks that the first frame is ready before playback, seeks forward and backward, and pauses and resumes the movie. It also checks the cover for a file without a video stream. Keep the test endpoints free during these runs. |
| Development scenes | `slide-test` generates the serialized table, simai notes, a slide code and a wifi slide. It checks the clock, pausing, stepping, looping, autoplay judgments and the error for an unknown table. `tools` sends the SampleScene batches to a loopback server in place of the external address, then plays, records and reopens a movie in FFmpegTest. Both exercise the debugger panels without an editor. |
| Recording | Exercise the local OBS protocol mock and software FFmpeg capture. Verify encoded frames and actual MP4 audio and video sample tables. The driver also checks that RenderingDevice renderers read frames back asynchronously and that only `gl_compatibility` waits for the GPU. `record` also retries once and checks that the closed canvas waits for the recorder before both scene changes. The minimized case verifies that capture continues even when the window cannot draw. `record-status` checks a full recording and the result carousel. `record-failure` blocks the output path in a new temporary profile and checks the failure icon and confirmation delay. |

The `hold-effects` case enables the original hold head display in its temporary profile. It checks four scored holds, eight judgment labels and both activations and releases of the prewarmed Unity hold effect. The `mobile-cache` case closes the player at the first Title frame on each launch. It verifies all four original score tables and checks the resulting SQLite database in read-only mode.

The following headless cases write short charts to the temporary profile and reuse the media of EX-AID. `mines` checks the displays of avoided mines and that only completed touches start a firework. `load-errors` checks the source messages for an empty chart, a syntax error, an unreadable track and a slide chain rejected by the note loader. It also checks the loading percentage and the button lights. `background` checks the brightness fade, the title of a score display, `mv_seek`, `mv_wait` and a movie that keeps running after the round has failed.

When available, `ffprobe` counts decoded frames and `ffmpeg` checks changes across downsampled frames with audio disabled. The driver removes its temporary MP4 after analysis. The gameplay tests use temporary settings and score storage. They keep output muted. The selected charts come from the local checkout. Do not commit test profiles, recordings, logs, exported players or copies of the chart library.

## Optional full library replay

```sh
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case library
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case library --song MAJTITLE --song EX-AID
```

This longer test is separate from `--all`. It reads the available levels from the checkout's `Original/*/maidata.txt` files and opens a new process and temporary profile for each song. Pass the exact song title from the chart when selecting individual songs. Each run enables autoplay through the settings screen, cycles the available levels using the list controls and waits for real-time playback, the result animation and the return to List. It compares loaded notes, critical judgments, the displayed totals and DX score. It also checks that autoplay leaves the guest score empty. The individual logs are under `song-*/library.log` in the printed validation directory. Use the `player` and `touch-groups` cases to exercise simulated manual input separately.

## Optional device tests

```sh
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case native-audio
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case view-native view-peak
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case native-record
python3 -B Tools/Tests/Modules/GodotPlayerValidation/verify.py --case hardware
```

The native tests require a working audio device. `native-audio` and `native-record` check the shared negative pre-roll of the music and answer channels and compare their playback clock against the timeline at seven points. `view-native` and `view-peak` verify BASS with loudness normalization on and off, including the switch to frame-driven answers when previewing at 1.25×. The two recording cases require a graphical desktop. `native-record` tests the original BASS capture path during a full round. `hardware` requests the hardware encoder and runs through the result. Inspect encoder selection in the log. The portable suite leaves these tests out.

## Android emulator

Use an isolated ARM64 Android debug emulator with a 540 × 960 portrait display and a debug APK from `Tools/Godot/export_player.py android`. Configure the isolated profile with the BASS Simple backend, debug logging, manual play and muted master volume. Import the existing MAJTITLE chart with its track, select Easy 3, and keep List in the foreground. Ensure the desired emulator is the one identified by the explicit serial. The script rejects physical devices.

```sh
python3 -B Tools/Tests/Modules/GodotPlayerValidation/android_replay.py --serial emulator-5554
```

Add `--resume` to check a Home and relaunch cycle before playing. Add `--scaled` with custom rendering quality, system scaling at 80 percent and render scaling at 75 percent. It checks the actual display surface and the game render target before and after the replay. The script uses the source synchronization trace to time touches, validates the judgment sum and DX score, returns to List and checks the persisted play count. It intentionally creates one play in the emulator's test profile.

Use `--keyboard enabled` with the keyboard ring selected, or `--keyboard disabled` with another input device. The driver sends W and Q through Android and checks whether the difficulty changes. Add `--input-only` to stop after the input check. For a full replay, `--max-clock-error-ms 15` sets an optional 15 ms threshold on the logged clock deviations. Report the emulator frame rate, host load and measured deviations separately from physical device tests.

## Scope

A loaded scene establishes resource compatibility. Compare its controls and rendered output separately. Named pipes exercise the protocol without physical hardware. Loopback tests cover the local client behavior. Platform exports and emulator tests still require target-device checks for timing, drivers, codecs, permissions, signing and input. For the original Unity suite, use the pinned Unity version and the procedures in [Assets/Tests](../../../../Assets/Tests/README.md). Compare failures against an unmodified checkout at the same revision.
