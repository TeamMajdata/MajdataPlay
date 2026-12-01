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
| `ControllerProfileRegistryTest` | onii-mai (IF0 IO4, IF1 keyboard left unclaimed, named touch/LED CDC with data interfaces, NFC and command ignored, keyboard button mode), Maimoller HID report layouts, wrong VID/PID, an unrelated IO4 board sharing `3235:33`, missing or partial strings before permission (awaiting permission, then verified against the IF0 IO4 / IF1 keyboard composite layout), duplicate interfaces, two attached controllers, a denied identifiable device never hiding a granted one, HID report-descriptor parsing |
| `HidReportQueueTest` | every raw HID report delivered in order with the 5-byte header (flags and connection generation), quick press/release between polls, truncation, bounded overflow, release flags on disconnect, reader failure and same-profile reconnect, background discard and the neutral report required on return |
| `UsbRecoveryTest` | detach filtering (unrelated and unnamed detaches), permission bookkeeping per attachment with process-wide request tokens (stale and device-less replies, also across successive hosts), denied candidates skipped, input gated until the Activity is both resumed and focused, generation-scoped handles and retry backoff |
| `InputSnapshotTest` | held state, observed ON/OFF, latched edges, side-effect-free diagnostics (including Maimoller input decoded in Unity, never delivered as game edges), per-stream expiry, neutral gate, keyboard mute, center press count between polls (C1, release, C2 is two; a slide is one) |
| `KeyboardStateTest` | controller keyboard routing and text-field focus |
| `ProtocolTest` | touch stream parser, Mai2LED framing, IO4 report decoding |
| `LedTest`, `LedOutputTest`, `Io4OutputTest`, `CeilingOutputTest` | LED framing, acknowledged delivery, retries, background blanking, IO4 ceiling output |
| `LightingHeartbeatTest` | a steady Oniimai ring and ceiling color resubmitted every 400 ms stays lit past the one-second timeout, and blanks once submissions stop |
| `MaimollerOutputTest` | Maimoller LED output kept until written, newest frame retried on the output backoff without closing input, final blackout written before the handle closes, and a blackout written on close after a lit frame without Unity's blackout |
| Display and dashboard tests | external display geometry (`DisplayGeometryTest` also holds the rotation angles and texture-matrix corner and aspect checks formerly at the end of `InputSnapshotTest`), output mode (any positive game frame rate, supported-rate fallback), surface retirement and the player fence, holder tracking, dashboard Back ownership, layout, widget fields, text catalog and theme resources |
| `RouteLifecycleTest` | live opt-out releasing the HDMI surface through the owning player's acknowledgement while the Activity runs, refused-detach retries past 60 refusals, no detach while a newer session claims the route, a USB-only re-enable on the same Activity letting the prior session drain, drained sessions leaving the shutdown list, engine shutdown waiting for `finishDestroy` |
| `ControllerSessionsTest` | the stopping session moving from live to retiring in one step, so a concurrent Unity `displaySession()`/`displayEpoch()` poll reads 1/1 before, during and after the USB receiver teardown while the detach is refused and 0/2 only after Unity accepts it, and never 0/0 across 200,000 handoffs |
| `DisplayHandshakeTest` | external display offered to Unity before it binds, matching authorization, stale or withdrawn candidates ignored, candidate visible until the bind published its render session |
| `RenderSessionTest` | the render session Unity reads stays nonzero while Unity refuses the detach, and becomes zero once a detach is queued |
| `DashboardArtworkTest` | latest cover and graph kept for the process and replayed into a recreated Activity's session, a newer image never overwritten by an older replay, no decoding while external output is off |
| `TextAutoSizeTest` | default dashboard sensor widget keeps the themed text size on API 25 and auto-sizes from API 26 |
| `UsbAttachAliasTest` | USB attach alias reconciled at a cold start with the feature off, written only when its state differs (uses the `android.content` fakes) |

## Java HID transport checks

```powershell
./Tools/Tests/Modules/AndroidControllerValidation/run-hid.ps1 -JavaHome $jdk
```

`run-hid.ps1` compiles the production `UsbIo` transport against the Android USB
fixtures in `hid-transport/` and runs `UsbTransportTest` twice: with API level 26
(timed `UsbRequest` path) and API level 25 (untimed request path, unblocked by
cancellation and closing). Both paths take the transferred length from the buffer
position, so short reads and short writes are asserted on API 25 as well. It covers
interrupt OUT versus SET_REPORT output, short and stalled output, output re-armed
after a failure, cancellation and late completions, numbered and unnumbered Dao
reports with the HidSharp-style report-ID slot, quick press/release delivery, and the
CDC reader (timeouts stay idle, a bounded run of fast read errors ends the reader).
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
