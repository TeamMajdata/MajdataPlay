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
FrameMerge: 27829 checks passed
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

The controller protocols, lighting state machines, profile matching and input semantics now live in C#
(`Assets/Scripts/IO/Devices/General/`, `Dao/` and `AndroidUsb/`); their former Java tests are ported to
`Tools/Tests/Modules/IOValidation/` and the EditMode suites. The Java tests cover the generic transport.

| Test | Coverage |
|---|---|
| `UsbDiscoveryPlanTest` | the candidate rules Unity installs (exact VID/PID, normalized product or interface name prefixes, nothing without rules, a shallow product-name prefix without interface names), process-unique attachment tokens that a reattached device never reuses, process-wide catalogue revisions that a recreated Activity's catalogue continues, the descriptor snapshot JSON (byte-identical to the fixture the C# parser checks) with denial, protected strings, outstanding permission and HID report sizes by ID, incomplete descriptor probes (`openDevice()` returning null after the grant) republished and probed again on a bounded backoff until the Maimoller report layout appears, staggered incomplete probes of two attachments that each keep their retry on schedule after the other one settles (the single callback follows the earliest outstanding deadline), and the open plan: parsing in the C# writer's form, the HID channel's exact alternate, endpoints, report size and frame lifetime, an output-only HID channel without an IN endpoint (accepted only when it carries output), the plan ID Unity gave the plan (absent means none, negative rejected), keyboard routes, rejected versions, duplicate slots, empty terminal steps and out-of-range bytes, and the recheck against the current descriptor (missing or foreign endpoints, repeated interfaces, a claimed keyboard interface); the channel incarnations that reject a reopen request of a retired handle and keep a channel paused while its handle is already closed; and the master switch transitions, where an off and an on queued before the UI thread runs stop the old session and start a new one |
| `UsbBatchGoldenTest` | the Java batch writer equals the C# golden vectors byte for byte: `UsbFixtures.GoldenBatchHex` and `UsbFixtures.GoldenKeyStateBatchHex`, the 96-byte batch of a 129-event key overflow whose key state record (kind 9) holds the four-byte little-endian held mask; the 60-byte header names the binding plan ID (5 in the gameplay vector, reset to zero by an unbind); the vectors are read from the C# fixture itself |
| `UsbBatchUnbindTest` | the final drain of an ended binding: a complete A1 tap queued before an unbind is still drained by the next poll (both reports, under the ended binding's generation and plan, no catalogue revision, flagged `FLAG_UNBOUND` so Unity releases what they leave held), followed by a reset batch without a binding; a replacement binding opened before the poll keeps its own reset and neutral gate and only its own records; stream chunks, owned keys and a gap in arrival order; no final batch without queued input; a pause drops the final records; a second ended binding while the first final batch is undrained drops its own records |
| `UsbHandoffTest` | the session handoff: a managed reopen that passed the host's generation check before the teardown never opens a connection once the teardown began or finished, a reopen whose transport opened while the teardown began closes it again and reports false, a reopen during the teardown leaves the open handle to the teardown's close steps, a resume after the teardown opens nothing; and the device ownership across hosts, where a replacement binding is parked without blocking its I/O thread and opens only after the previous owner released every handle, also after a teardown longer than five seconds, while a parked claim ends with its own binding; a descriptor probe that never opens a device another binding owns, spends no retry budget meanwhile and probes once the device was released; a replacement paused while parked that opens and writes nothing until it resumes; and a permission query that throws while the plan is rechecked, which releases the device at once so the parked replacement opens |
| `HidReportQueueTest` | every raw HID report delivered in order with its handle, time and binding generation, quick press/release between polls, a 300-byte report kept whole, bounded overflow with a gap before the retained report, lifecycle and completion records merged in arrival order with their own capacity, a lost binding's accepted report drained once more in its final batch before the release, a bare rebind (reset) and a physical reattachment (reset and neutral), background discard and the neutral report required on return, owned key taps and text-focus muting that removes an undrained press, and a key overflow replaced by the authoritative held-key state, so a dropped key-up never leaves a key held |
| `CdcStreamQueueTest` | the preallocated CDC ring: bytes copied before the reader reuses its buffer, one-byte chunks, wrapping, an overflow refused whole with one gap counting every later byte of its slot while other channels keep theirs, focus flushes; and the acknowledged channel I/O Unity's managed worker takes with `waitUsbIo` (wakeable wait, handle-tagged replies, write results, terminal replies matched across chunks, replies of a retired handle that neither confirm a step nor complete a fence, a stray byte or a valid reply of another command that leaves the fence ambiguous, a command without a known reply completed only by its settlement, a settlement that names its command, close) |
| `UsbOutputWorkerTest` | latest-frame coalescing while a write is in flight, the failure backoff with a newer frame and output re-arm, the prearmed blackout written once after a lit write and serialized behind the write in flight, a blackout pending during a backoff written at once, no blackout on a never-lit idle handle or after the game's own blackout, pause and resume restoring the newest desired frame (a dark frame queued behind an in-flight lit write is never followed by lit again), a frame darkened one second after the game's last renewal without any Unity call and shown again by a renewal, a failed lit write whose 2000 ms retry would outlive the frame darkened at its expiry instead of ever retrying the stale payload, acknowledged commands in order with every result, terminal steps confirmed by their exact replies or left unconfirmed at their deadline, and the delayed `0x31` ACK of a gameplay command fenced before the blackout, so it never confirms blackout step 0, also after a stray byte and 35 ms of silence with a board that answers only eight of the nine blackout commands; an unrelated `0x3C` ACK that never completes the fence of an outstanding `0x31`, so its delayed ACK never fills blackout step 0; a retired handle's writer that resumes after the handle swap and never touches the current handle's outstanding command; a frame 700 ms old at its submission darkened 300 ms later at its game deadline; a lit retry whose blocking re-arm outlasts the deadline written dark instead; replies of a retired handle confirm nothing, and a command the managed worker settled needs no fence; a refreshed handle that showed a lit frame keeps the game's explicit dark frame refreshed across pause and resume while a never-lit one stays untouched, a pause or close accepted during a blocked re-arm drops the lit retry so the blackout is the only write, and the refresh of a frame with a lifetime, also a dark one, ends at its expiry until a renewal; with a 600 ms lifetime, a 150 ms refresh and a 900 ms retry, a failed refresh of the dark frame the lamps already show is dropped at its retry after the lifetime ended, while the failed blackout of an expired lit frame is still retried |
| `UsbBindingSlotTest` | the host's binding and its keyboard owner published and retired as one value: an old binding's failure that retires it and pauses while a replacement is connected never clears the replacement's keyboard owner when it resumes, so the replacement's keys still become game buttons; changes without the binding lock are rejected |
| `UsbForcedProbeTest` | the forced HID report probe policy of the candidate rules and the open plan's recheck of a required layout (unavailable layout, numbering, gameplay input report ID and minimum payload, input length, output report); the captured V0066 descriptor, also with only its input report ID changed from 1 to 2, which is rejected before opening; and a layout that changed from 64 to 32 input bytes while attached, whose complete recheck read replaces the kept descriptor so the next selection plans for 32 bytes without another probe |
| `InsetsPlacementTest` | the switch-to-external button placed again after every window insets dispatch, also one that changes neither its bounds nor its display: the insets are never consumed, dispatches coalesce into one placement after the dispatch, and the button's removal cancels a queued placement |
| `UsbKeyboardOwnershipTest` | keys routed only while the bound attachment is the single attached USB device with its vendor and product IDs; the hot plug of an identical controller: with `001/004` bound and the enumeration still queued, a key-down from `001/005` presses nothing because key-downs read the device list right then, and A1 held on `001/004` is released by the attach recheck or by the next key-down, so it is never stranded; a failed device list read routes no key |
| `DashboardDiagnosticsTest` | diagnostics accepted only for the live dashboard token and binding, the transport status until Unity published, all 34 sensors, P1 at slot 9 shown at dashboard bit 8, side-effect-free reads, per-source expiry at Unity's deadlines (a touch captured at 1500 ms valid at 2000 ms and expired at 2001 ms), local clearing on deactivation and a new token for a recreated dashboard |

| `HidReportInfoTest` | HID report-descriptor parsing moved from the former profile registry test: numbered and unnumbered Dao layouts, HidSharp-style lengths with the report-ID slot, push and pop, long items, malformed descriptors |
| `UsbRecoveryTest` | detach filtering (unrelated and unnamed detaches), permission bookkeeping per attachment with process-wide request tokens (stale and device-less replies, also across successive hosts), denied candidates skipped, input gated until the Activity is both resumed and focused, generation-scoped handles and retry backoff |
| `KeyboardStateTest` | the controller keyboard router configured from the plan's routes (P1 at slot 9), ownership from press to release, text-field focus and muting, and an empty plan routing nothing |
| Display and dashboard tests | external display geometry (`DisplayGeometryTest` also holds the rotation angles and texture-matrix corner and aspect checks of the former `InputSnapshotTest`), output mode (any positive game frame rate, supported-rate fallback), surface retirement and the player fence (an accepted detach is never issued again; a refused hand-off rollback retries its phone rebind and is released by the acknowledged retry, the next route, a later route another tracker of the same player confirmed, or the engine shutdown; a delayed fence only starts the same epoch's confirmation again, so a phone view Unity already reattached keeps rendering and the HDMI surface is released once), holder tracking, dashboard Back ownership, layout, widget fields, text catalog and theme resources |
| `RouteLifecycleTest` | live opt-out releasing the HDMI surface through the owning player's acknowledgement while the Activity runs, refused-detach retries past 60 refusals, no detach while a newer session claims the route, a USB-only re-enable on the same Activity letting the prior session drain, drained sessions leaving the shutdown list, a refused hand-off rollback of a stopped session that drains once the re-enabled session of the same Activity confirms a route on the shared player (without ever rebinding over it) or once its own rebind retry is accepted, engine shutdown waiting for `finishDestroy`, and `RETURNING` never collapsed into 0 by another session while any positive session still wins |
| `ControllerSessionsTest` | the stopping session moving from live to retiring in one step, so a concurrent Unity `displaySession()`/`displayEpoch()` poll reads 1/1 before, during and after the USB receiver teardown while the detach is refused and 0/2 only after Unity accepts it, and never 0/0 across 200,000 handoffs |
| `DisplayHandshakeTest` | external display offered to Unity before it binds, matching authorization, stale or withdrawn candidates ignored, candidate visible until the bind published its render session |
| `RenderSessionTest` | the render session Unity reads stays positive while Unity refuses the detach, reads `RETURNING` (-1) once a detach is queued, and becomes zero only after the phone surface was confirmed; a surface bound while returning owns the output |
| `ExternalHandoffTest` | the two-phase phone-to-external hand-off against a stand-in player through the real reflection adapter: the phone view stays attached until both the owning player's route fence and the first external buffer arrived, in either order; a cold player that refuses is retried, a failed submission leaves nothing outstanding, a duplicate tap is coalesced, a same-holder resize invalidates the submission, cancellation, timeout and stale acknowledgements of an earlier submission never commit, a replaced player or phone view never commits, a rollback queues the still-attached phone holder again (or detaches the window without a valid holder), a refused rollback is reported, a never-attached cold-start view only gets the override, and the commit stops observing the holder before its own removal destroys it; the first buffer is only a successful copy of the submitted surface (`FirstFrameProbe`), so a TextureView update after a resize or visibility change and the route confirmation, both before any producer buffer, never remove the phone view, and stale copies or copy failures keep it attached |
| `PlayerDisplayAccessTest` | the reflective split of Unity's `displayChanged`: `updateDisplayInternal(int, Surface)` and `mMainDisplayOverride` resolved with their exact types (missing, `void`, non-boolean, static or other-parameter members are unavailable), a submission that queues window 0 only and never touches the flag or a view, and a commit that sets the flag before it removes an attached phone view, leaves a never-attached view alone, refuses a view of another parent or a missing frame, and clears the flag again when the removal fails |
| `PhoneSurfaceReturnTest` | the return to the phone completes only after the owning Activity's phone holder is valid and a fence started after that holder update confirmed it: an already-valid holder, a late holder, stale fences and callbacks of other holders, a replaced view, a surface destroyed while the Activity is stopped, a slow fence never overtaken by its own retries, and cancellation |
| `DashboardArtworkTest` | latest cover and graph kept for the process and replayed into a recreated Activity's session, a newer image never overwritten by an older replay, no decoding while external output is off |
| `TextAutoSizeTest` | default dashboard sensor widget keeps the themed text size on API 25 and auto-sizes from API 26 |
| `UsbAttachAliasTest` | USB attach alias reconciled at a cold start with the feature off, written only when its state differs (uses the `android.content` fakes) |

## Java HID transport checks

```powershell
./Tools/Tests/Modules/AndroidControllerValidation/run-hid.ps1 -JavaHome $jdk
```

`run-hid.ps1` compiles the production `UsbIo` transport and the output worker against the
Android USB fixtures in `hid-transport/` and runs `UsbTransportTest` twice: with API level 26
(timed `UsbRequest` path) and API level 25 (untimed request path, unblocked by
cancellation and closing). Both paths take the transferred length from the buffer
position, so short reads and short writes are asserted on API 25 as well. It covers
interrupt OUT versus SET_REPORT output, short and stalled output, output re-armed
after a failure, cancellation and late completions, numbered and unnumbered Dao
reports with the HidSharp-style report-ID slot, quick press/release delivery, the
CDC reader (timeouts stay idle, a bounded run of fast read errors ends the reader),
a CDC port opened from a plan: explicit data interface and endpoints, line coding
with stop bits and parity, DTR/RTS, and the CDC union lookup; a HID channel opened from
a plan: the planned alternate setting and endpoints instead of the last matching ones,
reads sized from the planned report length (a 300-byte report arrives whole), no reader
before `start()` and none at all after a failed claim or a missing planned endpoint; and
descriptor probes: `openDevice()` returning null or unreadable report descriptors yield an
incomplete probe, the shallow snapshot carries the product string, and a report descriptor
length is read for its own alternate setting (IF0/alt0 advertising 63 bytes is read whole
although IF0/alt1 advertises 20). An output-only HID
channel (a banner whose plan names no IN endpoint) claims and queues no IN request and
starts no reader; driven by the real output worker it writes the 64-byte `0x10` report to
interrupt OUT, darkens it after its one-second lifetime, blacks it out on pause and close,
re-arms a failed write without a reader, and without an OUT endpoint uses SET_REPORT.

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
