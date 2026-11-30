# Answer track validation

Checks the backend-independent part of the answer track: the sample placement,
the truncation that keeps one answer sound from overlapping itself, the mixing of
the normal and mine sounds, the configurable latency compensation and the WAV
byte source.

The project links the production `AnswerTrackContent`, `AnswerTrackRenderer` and
`AnswerTrackWav` sources. It does not use BASS, Unity or an audio device, so it
proves only the PCM the backend receives, not the device output.

Run from the repository root with .NET SDK 9 or newer:

```powershell
dotnet run -c Release --project Tools/Tests/Modules/AnswerTrackValidation/AnswerTrackValidation.csproj
```

Build output goes to `Temp/AnswerTrackValidation`. The final line is
`ANSWER_TRACK_VALIDATION_PASSED` or `ANSWER_TRACK_VALIDATION_FAILED`, and the
exit code is nonzero on failure.

Cases:

- an onset lands on the exact frame of its output time, and the frame before it is
  silent;
- a later onset of the same sound cuts the previous tail at its own frame, while
  the normal and mine sounds may sum;
- a positive delay shifts every onset by exactly the rounded frame count;
- the WAV header describes 16-bit PCM with the track format and the exact data
  size;
- reads at arbitrary file offsets, including offsets that cross the header or
  start inside a frame, return the same bytes as a full sequential read.
