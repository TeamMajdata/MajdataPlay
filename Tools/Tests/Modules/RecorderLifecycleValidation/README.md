# Recorder lifecycle validation

Requires .NET 9. From the repository root:

```powershell
dotnet run --project Tools/Tests/Modules/RecorderLifecycleValidation/RecorderLifecycleValidation.csproj -c Release
```

This executable links the complete production `FFmpegRecorder`, `IRecorder`, and
`IAudioRecorder` sources. Narrow substitutes provide a controllable camera
capturer, audio source, muxer, and in-memory storage; the capturer and muxer
substitutes stand in for the public types of the FFmpeg plugin's optional
`MajdataPlay.FFmpeg.Recording` assembly (namespace `MajdataPlay.FFmpeg`). The production recorder
starts its real background PCM drain task; no Unity, BASS, GPU, or FFmpeg native
library is loaded.

Cases cover successful output and source cleanup, passing the audio recorder's
measured playback delay to the muxer, independent recording gain, peak
protection through the final drain, peak reset on reuse, nonfinite input,
audio read/write failures, off-thread muxing, file transfer and cleanup,
waiting for video finalization after another source fails, mux and output move
failures, recoverable source retention, audio/video stop failures, initial path
creation and capturer start failures, and asynchronous disposal.

The save tests install a simulated player synchronization context and
pause both a same-provider move and a cross-provider copy. Unrelated
player work must still run. Repeated stops, navigation and the next
capture must wait for publication and cleanup. Disposal while waiting
must cancel the requested restart without discarding the previous file.
Replacing the recorder cannot release that wait. Canceling a pending
start and requesting another during the same save must deliver any
startup error to the latest caller. A failed transfer keeps the completed
container and the original inputs. Concurrent stops must share a single
task. The result screen can inspect a failed take without rethrowing it
on idle stop or disposal, and the next start clears the previous outcome.

Artifacts stay under ignored `Temp/RecorderLifecycleValidation/`. Passing these
tests verifies managed lifecycle and file ownership decisions only. It does not
validate actual media timestamps, codecs, Unity rendering, native storage, or
device capture. The game menu still uses OBS; this harness does not enable the
FFmpeg recorder there.
