# Android USB controller validation

Standalone checks for the Android USB controller feature. They run outside Unity and
without an Android device, and complement the Unity Test Framework suites
`Assets/Tests/EditMode/Game/IO/AndroidControllerTests.cs`,
`Assets/Tests/EditMode/Game/IO/DaoProtocolTests.cs` and
`Assets/Tests/EditMode/Plugins/Rendering/MajAndroidDisplayScalerTests.cs`.

All commands run from the repository root. Outputs stay in the ignored module-local
`.work/`, `FrameMerge/bin/` and `FrameMerge/obj/` directories.

## Prerequisites

- .NET SDK 9 or newer for the managed checks. No NuGet packages are required.
- JDK 17 or newer for the Java checks, for example the JDK bundled with Unity's
  Android Build Support (`<Unity>/Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK`).
  No Android SDK or device is needed: Android framework classes are replaced by the
  JVM fakes in `fakes/` and the USB fixtures in `hid-transport/`.

## Managed frame and result checks (FrameMerge)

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
a check fails.

## Java logic checks

```powershell
./Tools/Tests/Modules/AndroidControllerValidation/run.ps1 -JavaHome $jdk
```

`run.ps1` compiles the Android-independent production classes of
`Assets/Plugins/Android/src/java/net/majdata/majdataplay/androidcontroller/` with the
JVM fakes and runs every test class. Each test prints `PASS: ...` (or a check count)
and the script ends with `PASS: <n> Android controller Java test classes`; the
first failure throws and stops the script.

| Test | Coverage |
|---|---|
| `ControllerProfileRegistryTest` | onii-mai (IF0 IO4, IF1 keyboard left unclaimed, named touch/LED CDC with data interfaces, NFC and command ignored, keyboard button mode), Maimoller HID report layouts, wrong VID/PID, an unrelated IO4 board sharing `3235:33`, missing strings before permission, duplicate interfaces, two attached controllers, HID report-descriptor parsing |
| `HidReportQueueTest` | every raw HID report delivered in order, quick press/release between polls, truncation, bounded overflow with resynchronization |
| `UsbRecoveryTest` | detach filtering (unrelated and unnamed detaches), permission bookkeeping per attachment, generation-scoped handles and retry backoff |
| `InputSnapshotTest` | held state, observed ON/OFF, latched edges, side-effect-free diagnostics, per-stream expiry, neutral gate, keyboard mute |
| `KeyboardStateTest` | controller keyboard routing and text-field focus |
| `ProtocolTest` | touch stream parser, Mai2LED framing, IO4 report decoding |
| `LedTest`, `LedOutputTest`, `Io4OutputTest`, `CeilingOutputTest` | LED framing, acknowledged delivery, retries, background blanking, IO4 ceiling output |
| Display and dashboard tests | external display geometry, output mode, surface retirement and the player fence, holder tracking, dashboard Back ownership, layout, widget fields, text catalog and theme resources |

## Java HID transport checks

```powershell
./Tools/Tests/Modules/AndroidControllerValidation/run-hid.ps1 -JavaHome $jdk
```

`run-hid.ps1` compiles the production `UsbIo` transport against the Android USB
fixtures in `hid-transport/` and runs `UsbTransportTest` twice: with API level 26
(timed `UsbRequest` path) and API level 25 (untimed request path, unblocked by
cancellation and closing). It covers interrupt OUT versus SET_REPORT output, short
and stalled output, cancellation and late completions, numbered and unnumbered Dao
reports with the HidSharp-style report-ID slot, and quick press/release delivery.
Expected output:

```text
PASS: <n> real HID transport checks (API 26)
PASS: <n> real HID transport checks (API 25)
```

## Limits

These checks exercise logic and transport code against fakes only. They do not
exercise the Unity input pipeline, JNI bindings, Android's USB host stack, USB
permission dialogs, real controller firmware, external displays, Android View
rendering or any graphics backend. Passing them does not establish Unity Editor,
Player, or on-device behavior; those require the Unity Test Runner and hardware
validation with an onii-mai or Maimoller controller and an external display.
