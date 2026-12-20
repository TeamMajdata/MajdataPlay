# Android BASS output capture

The game records the BASS device mix after track gains and before the
playback volume effect. BASS processes higher priorities first. Both the
native and managed taps use INT32_MIN + 1. The playback volume effect uses
INT32_MIN, so muting playback does not mute the recording.

The Android device DSP and its
unbuffered silent latency probe run entirely in native code. A managed pause
must not stall either callback. The probe is private to the recorder. The
audio manager keeps ownership of the device output stream.

The DSP stores each sample block with its elapsed mixer time and output
latency. The probe includes the current block. A valid queue shorter than
one block means zero waiting time for its first frame. Only a failed query
leaves the latency unknown. This prevents a burst of catch-up callbacks from
reusing an older positive latency and inserting unnecessary silence.

A bounded single-producer, single-consumer queue keeps the samples
valid until the managed reader releases them. The read side runs under the
existing recorder gate. The first sample includes the measured device delay.
Afterwards the recording follows the sample clock. A change in queue depth
alone does not establish that any audio was lost.

For a late callback, the reader projects up to three following timestamps
back to the head sample using the actual preceding block lengths. If a
callback catches up, the mix remains contiguous. Only a sustained deficit
above the existing threshold adds silence before the late block. The reader
can leave a pending block queued without waiting on the audio thread. Stop
detaches the DSP and allows a final drain even if there are no later blocks.
A subsequent start resets the queue and counters.

The queue assumes one mixer writer per attached DSP. Callback lengths are
bytes. Handles, flags and integer results use 32 bits on both Android ABIs.
Native pointers have the width of the corresponding ABI. Times cross the C
boundary as pointers to doubles. No managed callback, C long or C++ structure
layout crosses that boundary.

## Build and test

Use Python 3, the project's pinned Unity Android NDK, and the Android BASS
libraries already in Assets/Plugins/Un4seen.Bass. From the repository root run

```sh
python3 Tools/Native/AndroidAudioCapture/build.py --test
python3 Tools/Native/AndroidAudioCapture/build.py
python3 Tools/Native/AndroidAudioCapture/build.py --check
```

Use `--unity` to select the Unity Hub version directory outside the standard
macOS location. Both Android libraries must build before either is installed.
The check validates the ABI, BASS dependency, C exports, 16 KiB LOAD alignment
and exact bytes against the installed Unity assets. Keep their Unity platform
filters and GUIDs.

The host tests use Clang and AddressSanitizer/UndefinedBehaviorSanitizer.
QueueTests stresses concurrent reads and writes, wrap, full queues and reuse.
TapTests supplies deterministic BASS functions to exercise the callback ABI,
format, latency, failure handling and lifecycle. These tests do not open a
physical audio device.

On a real device record a complete song through the result screen with both
HEVC and H.264. Check game output timings and Android AudioFlinger underrun
counters for the same active track, including during the scene change. Decode
both streams, check for unplanned silence and verify that no queued frames
were discarded. Also exercise a second start and backgrounding the app.

BASS API references include [device streams](https://www.un4seen.com/doc/bass/BASS_StreamCreate.html),
[DSP callbacks](https://www.un4seen.com/doc/bass/DSPPROC.html)
and [playback and decode positions](https://www.un4seen.com/doc/bass/BASS_ChannelGetPosition.html).
