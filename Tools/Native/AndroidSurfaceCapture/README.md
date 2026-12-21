# Android Vulkan recording plug-in

MajdataPlay uses this preloaded Unity plug-in for Android H.264 and HEVC
recordings. The scene color stays on the GPU. A Vulkan blit flips the resolved
MRP image vertically into the encoder swapchain. MediaCodec compresses it.
Only compressed packets are passed to the game's storage layer via custom AVIO.
The regular FFmpegRecorder still owns audio, final muxing and recovery files.

## Build and verify

Use the Unity version pinned in ProjectSettings/ProjectVersion.txt with Android
Build Support, its bundled NDK and Python 3. Install Git LFS and initialize the
MajFFmpeg submodule including its nested FFmpeg.AutoGen headers. Run from the
MajdataPlay repository root.

```sh
python3 Tools/Native/AndroidSurfaceCapture/build.py
python3 Tools/Native/AndroidSurfaceCapture/build.py --check
```

Use `--unity` to select the Hub editor version directory. On macOS the default is
`/Applications/Unity/Hub/Editor/<version>`. For a separate checkout of the
same FFmpeg binaries, supply `--libraries <path-to-Native/Android>`. The builder
checks their hashes against the checkout or the pinned LFS pointers.
Use `--output` to write outside Assets. Both ABI builds must succeed before
the builder replaces the two libraries in
`Assets/Plugins/MajdataPlay/Rendering/Native/Android`. Preserve the existing
Unity importer metadata, including the CPU filters and preload flags.

The build checks the C exports, machine type, FFmpeg and Vulkan dependencies
and 16 KiB LOAD alignment. Use the same Unity NDK for byte comparison.
ARMv7 and ARM64 use pointer-sized handles, 32-bit session identifiers and
64-bit microsecond timestamps and file offsets. All AVIO callbacks use C calling
conventions. No platform-dependent C long crosses the boundary.

## Runtime contract

- AndroidCapturePolicy requires a verified, non-alias hardware component from
  Android's [MediaCodecInfo](https://developer.android.com/reference/android/media/MediaCodecInfo#isHardwareAccelerated())
  (API 29 or later), a supported bitrate mode and the exact size and rate.
  Surface input additionally requires COLOR_FormatSurface, MRP's resolved
  single-sample RGBA8 main-camera color and Vulkan swapchain support.
- A texture probe checks source metadata first. The actual provisional
  capture must then run for at least 250 ms and successfully mux at least
  `min(15, ceil(fps / 4))` packets within three seconds. The first packet
  must supply parameter sets, and header I/O must succeed. The four-second
  audio ring retains these samples until the PCM drain starts. A successful
  probe keeps the same encoder, file and clocks for the rest of the take.
- During setup or that live output check, Auto can discard a rejected
  take and retry the original hardware buffer input exactly once. Stop the
  provisional audio tap, release the GPU queue even for a rejected take,
  join the packet writer, then remove the temporary video. The next
  successful audio start clears all provisional samples. Cancellation,
  storage failures and unsafe teardown do not trigger a retry. A failure
  after confirmation ends the take without splicing the two paths.
- The explicit Surface and Compatibility modes each use one path. No codec
  substitution or software recording is allowed. The original camera path
  sets MajFFmpeg's `RequireHardwareEncoding` before the encoder options are
  copied. Hardware failure stops selection before any software encoder lookup.
  The game also checks the actual backend before its first camera callback.
- Render events carry a generation and bounded slot index. Unity owns the
  texture, command buffer and graphics queue. The acquisition worker prefetches
  one image only when the reported minimum is positive and the swapchain has
  more images than that minimum. A zero minimum gives no reliable indication
  of available buffers. In that case the worker waits until presentation
  before requesting another image (`prefetch=0`). The queue callback signals
  a semaphore per swapchain image and presents it after Unity has submitted
  the transfer. See the
  [Vulkan semaphore reuse guide](https://docs.vulkan.org/guide/latest/swapchain_semaphore_reuse.html).
- The game samples the monotonic clock near frame start. It filters jitter
  without filling real stalls. B-frames are disabled. Each submitted image has
  one timestamp, in order. Backpressure skips a frame and is counted.
  A count mismatch, invalid order or write failure fails the recording.
- On stop the queue callback retires GPU resources. The packet worker drains
  the codec before the managed stream is unrooted. If Unity loses a teardown
  event the host stops the packet worker and keeps outstanding graphics
  resources alive for a late event or device shutdown.

If the codec fails after a successful probe, the packet worker attempts
to finish the Matroska cluster containing previously accepted packets.
It skips this step on a broken muxer or output stream. The original error
remains the session result. A partial file is for recovery only and never
counts as a successfully saved recording.

## Diagnostics

The native plug-in writes each message to Android logcat with the
`MajSurface` tag. The game also drains a bounded queue into its runtime
log on the main thread at setup and shutdown. No game logger is called
from the graphics or packet thread. Each session latches the first error.
`detail` preserves the Vulkan or FFmpeg result where available, or a
packet index for order errors. The drain summary includes submitted and
written counts. A release timeout still reports unsafe cleanup to the
caller even if an earlier error was logged.

The initial acquire and each subsequent acquire have a 500 ms retry budget
shared by image acquisition and fence waiting. On `VK_TIMEOUT` or
`VK_NOT_READY`, the worker releases the swapchain lock before backing off.
Once it owns an image, it retries only that image's fence. The optional
`Acquire retries` summary counts these two cases as `image` and `fence`.
Exhausting the budget still reports `-21` with `detail=2`. Other Vulkan
errors propagate immediately.

| Code | Failure |
| --- | --- |
| -2, -3, -4, -5 | Missing session, release timeout, invalid options, setup exception |
| -10, -11 | Device unavailable, previous session active |
| -12 through -17 | Hardware codec unavailable, library mismatch, codec setup, missing window, allocation, codec open |
| -20 through -25 | Swapchain setup, image acquisition, source probe, texture access, command buffer, changed camera source |
| -26 through -29 | Queue submit, present, device reset, queue release |
| -30 through -35 | Packet receive, parameter sets, timestamp order, packet count, end signal, drain |
| -36 through -41 | Parameter extraction, header, packet mux, trailer, output I/O, no output |

The two additional C entry points return signed 32-bit integers.
`MajSurfaceWritten` returns a packet count or a negative error.
`MajSurfaceReadLog` writes at most the supplied byte count to a borrowed
buffer and returns the UTF-8 length without a terminator. The separate
warning output is a signed 32-bit flag. Neither pointer is retained.

## Tests

Exercise first-error retention, competing threads and bounded log delivery
on the host without a device or an Android SDK.

```sh
c++ -std=c++17 -pthread Tools/Native/AndroidSurfaceCapture/tests/CaptureDiagnosticsTests.cpp -o /tmp/maj-surface-tests
/tmp/maj-surface-tests
```

Run the swapchain regression tests with the Unity NDK headers and host C++
compiler. The tests script Vulkan results without loading a Vulkan driver.
This example uses the macOS toolchain.

```sh
NDK=/Applications/Unity/Hub/Editor/6000.3.17f1/PlaybackEngines/AndroidPlayer/NDK
c++ -std=c++17 -pthread -idirafter "$NDK/toolchains/llvm/prebuilt/darwin-x86_64/sysroot/usr/include" \
    Tools/Native/AndroidSurfaceCapture/tests/VulkanTargetTests.cpp -o /tmp/maj-vulkan-tests
/tmp/maj-vulkan-tests
```

Use [FFmpegGameValidation](../../Tests/Modules/FFmpegGameValidation/README.md)
and MrpCaptureValidation to check selection, clock behavior and the capture
bridge. Run the recording and setting contract EditMode tests in the pinned
Unity editor. These tests do not exercise Vulkan or MediaCodec.

For a physical Player test, record the same chart with Auto in HEVC and H.264.
Check the component name, surface dimensions, submitted and drained counts,
audio, video frame order, visible orientation and real presentation times.
Repeat with a different render scale to exercise setup fallback. In an
isolated test build, reject the first packet's parameter sets, repeat a
hardware PTS in the first few frames and stall the output counter. Verify
one hardware retry and a clean, playable file in each case. Repeat with
forced Surface and a rejected buffer encoder. Neither should start another
transport. Then try a rate the hardware rejects. Confirm that the game
continues without writing a software recording. Also test pause, returning
to the song list and a second recording in the same process.

For startup error handling, make the AVIO callback return `AVERROR(EIO)`
on its first write. Check for native result `-40`, one recording error,
no buffer retry and normal chart playback. Separately, make a verified
component unavailable when opening the buffer encoder. Its worker must
report the failure once. Expect no software attempt, no published video
and no leftover probe files in either case.

For a recovery regression, repeat a hardware PTS **after** the ready
message, for example when 45 packets have been accepted. Copy the game's
runtime log and the temporary video identified by its recovery message.
Run this check with FFmpeg and ffprobe on the host PATH. A header-only
file, missing frames, a second failure or a mid-take retry fails the test.

```sh
python3 Tools/Native/AndroidSurfaceCapture/tests/verify_partial.py MajPlayRuntime.log partial.video.mkv
```
