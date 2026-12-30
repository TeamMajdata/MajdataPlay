# MajAudio

The audio engine of the OpenHarmony version: decoding, mixing, speed changes, recording and a low-latency output through
OHAudio. The game uses it through the C interface in `include/maj_audio.h`. FFmpeg decodes the audio; it is not linked but
loaded at run time from the libraries that the game already contains.

| Path | Content |
| --- | --- |
| `include/maj_audio.h` | The public interface. `build.py` checks that the library exports exactly its functions |
| `src/engine*`, `src/channel*`, `src/recorder*`, `src/api.cpp` | Mixer, channels and recorder |
| `src/decoder*`, `src/feed*`, `src/ffmpeg*` | Decoding of files and progressive downloads |
| `src/tempo*` | Speed changes that keep the pitch |
| `src/output*` | Outputs: OHAudio device, offline rendering, and a placeholder for systems without a device output |
| `tests/` | Tests that run on macOS or Linux; `fake_ohaudio/` simulates the system library and its failures |

## Build and test

`build.py` needs Python 3.8 or later and, for the host, clang. The FFmpeg submodule provides headers and, for the tests,
libraries: `git submodule update --init --recursive`.

```bash
python3 build.py --test                                   # All tests
python3 build.py --test tempo output_clock                # Some tests, with their measurements
python3 build.py --test --sanitize thread                 # Or address, which includes undefined behavior
python3 build.py --host /tmp/majaudio                     # The library for this computer
python3 build.py --ohos                                   # The library of the game, with the NDK of DevEco Studio
python3 build.py --ohos --sdk PATH --output DIRECTORY     # Another SDK or NDK, another destination
```

`--ohos` writes `Assets/Plugins/OpenHarmony/MajAudio/arm64-v8a/libMajAudio.so`, which is committed: build it again after
every change of `src` or `include`. The same sources and tools give the same bytes in any directory. On a computer that
cannot run the compiler of the NDK, set `OHOS_LLVM_HOME` to an LLVM 17 or newer with `bin/clang++`, `ld.lld`, `llvm-nm`,
`llvm-readelf` and `llvm-strip`, as for the FFmpeg build.

Before it installs the library, `--ohos` stops unless

- it is an AArch64 library with 16 KiB pages and the right SONAME,
- it needs only `libc`, `libohaudio`, `libqos` and `libhilog_ndk.z`, and contains its C++ runtime,
- it exports the functions of `maj_audio.h` and nothing else,
- every system function that it imports exists in API 13, according to the headers of the NDK. Newer functions must be
  looked up with `dlsym`. The C library states no levels, so the script only lists what it imports from there.

## Output on OpenHarmony

- The low-latency path of phones often takes only 16-bit samples at 48 kHz, so that format is requested first. Float
  samples are used where the normal path is all there is.
- The system may refuse the low-latency path late. The output checks the latency mode after the creation, and the fast
  status after the start and after a change of the route. It opens the stream once more when the path was refused.
- A stream that can be created but not started is no reason to give up: the output goes on with the normal path. When no
  stream starts, for example during a call, the engine is created all the same. It reports that it is not running, knows no
  heard position, and tries again. Only a device for which no stream can be created makes the creation fail.
- Errors, callbacks that stay away for a second, and a device position that does not fit the audio any more lead to a new
  stream. Failed attempts are repeated after 250 ms, then ever more rarely, up to every 8 seconds.
- A forced pause closes the clock until the system ends the interruption. A suspended game holds no stream.
- `output_clock` fits a line through the timestamps of the device. The position that it reports never runs backwards during
  normal playback, and never beyond the audio that was rendered.
- The heard position is unknown while the device stands still: callbacks are 150 ms overdue, and all rendered audio was
  heard. The second condition spares Bluetooth devices, which take much audio at once and then pause. It also becomes
  unknown for at least 100 ms when it jumps by more than 150 ms, so the game notices and moves the music to its own time.
- The system gets a number instead of a pointer for its callbacks, because nobody knows whether it still calls back after
  the release of a stream. A number is never used again, so a late callback finds nothing and writes silence.
- After every start one line in the log shows what the device gave: `Audio stream: S16LE, 48000 Hz, latency mode fast, fast
  status fast, 240 frames per callback, latency ...`. It also goes to the system log with the tag `MajAudio`.

The simulated library cannot show how a real device behaves. Check latency, route changes and interruptions on a phone.
