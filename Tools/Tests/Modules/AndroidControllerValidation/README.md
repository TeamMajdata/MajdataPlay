# Android USB controller validation

Standalone checks for the Android USB controller feature. They run outside Unity and
without an Android device, and complement the Unity Test Framework suites
`Assets/Tests/EditMode/Game/IO/AndroidControllerTests.cs` and
`Assets/Tests/EditMode/Plugins/Rendering/MajAndroidDisplayScalerTests.cs`.

## Managed frame and result checks (FrameMerge)

Prerequisite: .NET SDK 9 or newer. No NuGet packages are required.

Run from the repository root:

```powershell
dotnet run --project Tools/Tests/Modules/AndroidControllerValidation/FrameMerge/FrameMerge.csproj
```

The harness links the production `AndroidControllerFrame` and
`DashboardStatsRetention` sources from `Assets/Scripts/IO/AndroidController/`
with test-owned checks:

- `FrameChecks.cs` covers the controller frame merge for all 34 physical touch
  bits and 8 ring buttons, held state versus rising edges, the P1 switch mapped to
  P1 or A4, malformed frames, the 34-to-33 click folding of C1/C2 into C,
  `max(phone + mouse, controller)` click arbitration per physical index, a press and
  release completed between two frames, one controller poll per game frame, and
  equality with the stock phone-plus-mouse click sum when no controller is attached.
- `StatsRetentionChecks.cs` covers final-result retention through the Result and
  TotalResult scenes, Game-to-Game retries, aborted games, course songs and the
  Practice transition.

Expected output ends with:

```text
FrameMerge: 264 checks passed
StatsRetention: 227 checks passed
PASS: Android controller managed checks
```

The process exits with code 1 and prints `FAIL:` with the failing check number when
a check fails. Build outputs stay in the ignored `FrameMerge/bin/` and
`FrameMerge/obj/` directories.

## Limits

These checks exercise pure managed logic only. They do not exercise the Unity input
pipeline, JNI calls, Android USB host transports, real controller firmware, external
displays, or any graphics backend. Results from this harness do not establish Unity
Editor, Player, or on-device behavior.
