# Answer track BASS validation

Checks the generated answer track against the real Windows x64 BASS and BASS_FX
libraries without an output device. The harness links the production
`AnswerTrackContent`, `AnswerTrackRenderer`, `AnswerTrackWav` and
`VirtualWavFileProcedures` sources with the ManagedBass core, BASSmix and
BASS_FX sources, and copies `bass.dll`, `bassmix.dll` and `bass_fx.dll`.

Run from the repository root with the .NET SDK that the other validation
projects use:

```powershell
dotnet run -c Release --project Tools/Tests/Modules/AnswerTrackBassValidation/AnswerTrackBassValidation.csproj
```

Build output goes to `Temp/AnswerTrackBassValidation`. The final line is
`ANSWER_TRACK_BASS_VALIDATION_PASSED` or `ANSWER_TRACK_BASS_VALIDATION_FAILED`,
and the exit code is nonzero on failure.

Cases:

- the virtual WAV is accepted by BASS as a 10 s decoding stream;
- a click at 0.1 s decodes on the exact frame, is absent after a seek past it and
  appears at the expected offset after a seek before it;
- `BASS_FX_TempoCreate` accepts the virtual stream, and at 0% tempo the click
  keeps its exact frame, which is the chain the game uses at unmodified speed.

The validation also prints the click frame of a 50% tempo stream. That frame is
not asserted to be the source frame divided by the tempo ratio: a real tempo
change delays and smears transients by an amount that depends on the tempo, so
the game keeps the frame-driven answer path whenever the playback speed is not
1. The printed value documents that behavior, not a guarantee.
