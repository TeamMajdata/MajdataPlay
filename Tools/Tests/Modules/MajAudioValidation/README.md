# MajAudio validation

Runs the game's OpenHarmony audio classes (`Assets/Scripts/IO/Base/Audio/OpenHarmony`) against the real MajAudio library,
built for this computer. The engine uses its offline output: every callback happens when a check asks for it, so the checks
compare rendered audio with its source at exact frames and need no audio device.

The project links the production sources of the samples, the recorder, the download, the level measurement, the answer track
and the pre-roll wrapper. The logger, the settings, the array pool and the file system are test doubles in `Stubs`. All audio
is generated.

## Running

Build the library with Clang, then run the checks with .NET SDK 9 from the repository root. The library loads the FFmpeg
libraries of the game from `MAJ_AUDIO_FFMPEG_DIR`; that directory needs the Git LFS objects of the FFmpeg submodule.

```bash
python3 Tools/Native/MajAudio/build.py --host Temp/MajAudioValidation/native
export MAJ_AUDIO_FFMPEG_DIR="$PWD/Assets/Plugins/MajdataPlay/FFmpeg/Native/Linux/x86_64"
dotnet run -c Release --project Tools/Tests/Modules/MajAudioValidation/MajAudioValidation.csproj -- Temp/MajAudioValidation/native
```

On macOS the FFmpeg libraries are in `Native/macOS/arm64` or `Native/macOS/x86_64`. Further arguments run only the checks
whose names contain one of them. If the default SDK is newer and restore fails with `NU1101`, run from a directory with a
`global.json` that selects an installed 9.0 SDK and pass the project and the library directory by absolute path. Build output
goes to `Temp/MajAudioValidation`. The program prints `MAJAUDIO_VALIDATION_PASSED` and returns zero when every check passed.

## Checks

- Interface: structure sizes, the interface version, errors for invalid data and for a missing device, the report after the
  start, and that nothing the game calls in every frame allocates.
- Samples: start, restart, pause, seek, stop and end of sound effects and music, the limits of the volume, gapless loops,
  speed changes, the master volume, the output matrix, the heard position with an output latency, the exact position that is
  reported until a start is heard, commands during a suspension, and a start while the command queue is full.
- Tracks: the gain equals that of a `LoudnessMeter` fed with the same samples, decoded samples equal the file, lengths after
  resampling, and the channel handling of `BassTrackPcm` (a stereo track decodes to its left channel for mono).
- Alignment: the answer track equals the output of `AnswerTrackRenderer`, music and answers start at the same frame after a
  pre-roll and after a seek, and a group holds back its commands even when callbacks run between them.
- Recorder: exact frames before the master volume, the playback delay, lost audio, and disposal in both orders.
- Downloads: a preview from a loopback HTTP server with and without a content length, invalid, broken, cancelled and stalled
  responses, and that a full feed waits without reading or keeping a processor busy.
- Lifetime: members after the disposal, an engine released before its samples or while a download opens, disposal while other threads use a sample or
  create a stream, and finalizers.

## Limits

This is a CoreCLR test on a desktop computer. It covers neither the OHAudio output, the latency of a device, IL2CPP, the
integration in `AudioManager`, nor the scene lifecycle. The codecs themselves are tested by the native tests of
`Tools/Native/MajAudio`; only uncompressed files are used here.
