# I/O device protocol validation

Run from the repository root with .NET SDK 9 or newer:

```powershell
dotnet run --project Tools/Tests/Modules/IOValidation/IOValidation.csproj
```

The harness links the production device lifecycle, standalone keyboard device,
standalone `KeyboardHelper` mappings and sampling, Rosen/Yuan/Dao button parsers, serial and pipe parsers,
input frame state buffer, screen-touch/mouse samplers and pointer history, device
factory, serial/Dao LED encoders, and the NPro report framer/decoder with its light
board encoder. No NuGet packages are required. Transport,
Unity input controls, and game services are small test doubles. A programmable
position mapper supplies packed sensor/button results; this does not test Unity
raycast geometry or the Burst mapping cache.

Checks cover direct inheritance from transport bases, capability interfaces,
all twelve logical/keyboard/gamepad bindings, keyboard sampling and function-key
overlays, keyboard removal, key pulses between snapshots,
idempotent worker start/disposal, daemon configuration, cancellation
of blocked I/O, reconnection, player selection, malformed and fragmented reports,
press/release pulses between frames, repeated reads of shared device
capabilities, one snapshot per shared device, capability polling intervals,
disconnect release, all eight LED colors, brightness and checksum encoding,
change throttling, and output replay after reconnect.

The audio recorder buffer checks cover keeping the front pair of a multichannel
Bass mix, 16-bit to float scaling, wraparound, dropping new frames when full, and
whole-frame reads. They do not exercise Bass DSP callbacks or a real output device.

NPro checks cover the packed touch mask and both button bytes, short reports,
split and coalesced bulk chunks, oversized chunks, partial-report drops on disconnect,
the SEGA light board frame header, checksum, brightness, and escaping.

Dao factory checks cover all capabilities enabled with different input/output
connection options, LED-only mode with no input reads, input-only mode with no LED
writes, and all capabilities disabled. Enabled capabilities share one device and
one HID connection.

The shared Dao HID codec (`DaoProtocol`) checks cover every input bit for numbered
and unnumbered reports, the function-button masks, longer and short reports,
output framing, truncation, brightness scaling and zero padding, argument
validation, and byte-for-byte equality with the previous inline standalone decoder
and encoder over 2000 random reports each.

Pointer checks retain separate clicks from simultaneous fingers, both center
sensor halves, ended/missing pointer history, outer-ring/sensor transitions,
sensor-only gestures, touchscreen priority over mouse, release/disconnect, and
one main-thread sample per supplemental device per factory frame.

The General protocol checks (`GeneralProtocolChecks.cs`) link the pure C# codecs and
lighting state machines of `Assets/Scripts/IO/Devices/General/` and port the Java
`ProtocolTest`, `LedTest`, `LedOutputTest`, `Io4OutputTest`, `CeilingOutputTest` and
`LightingHeartbeatTest`: all 34 touch sensors, every split point and concatenated or
malformed touch streams, IO4 buttons and P1, the published Mai2LED vectors, escaped
checksums, wrong-source and wrong-command replies, NAK, the 700 ms timeout, late ACKs,
the `15070-04` identity, the 1/2/4/8 s retry and replay, the 33 ms cadence, the 2 s
health query, the 1 s staleness, the cabinet default and the acknowledged blackout.
The LED and ceiling workers run on a simulated millisecond clock.

The Android USB profile checks (`AndroidUsbProfileChecks.cs`) link
`Assets/Scripts/IO/Devices/AndroidUsb/` and the vendor profiles and port the Java
`ControllerProfileRegistryTest`: assembly registration discovery and ordering, General
(onii-mai) and Dao recognition, deterministic selection (current device, ordinal path, denied
attachments, one outstanding permission request), the candidate rules, descriptor and
open-plan JSON, the version-1 binary batch golden vector, and both drivers' per-source
input merging, expiry, gaps, stale handles, `RESET` versus `AWAIT_NEUTRAL`, center
clicks and latest-frame output. `Assets/Tests/EditMode/Game/IO/GeneralProtocolTests.cs`
holds the same cases as NUnit EditMode tests.

The General Android USB checks (`GeneralAndroidUsbChecks.cs`) are generated from
`Assets/Tests/EditMode/Game/IO/GeneralAndroidUsbTests.cs`, which stays the source of
truth: the unified General profile against the onii-mai and mai_pico descriptor layouts in
the IO4, Key1 and Key2 input modes (touch and LED ports, never the command line or AIME
ports, IO4 versus keyboard routing, the banner-only IO4 board of a keyboard mode), byte-exact
emulations of the whowechina/mai_pico firmware (`native_to_io4`, `send_touch`,
`assemble_cmd`, `led_write`, `hid_proc` and the NKRO key maps), the controller type and
input mode preferences, and their live switching on a connected controller (reopen with
the new plan, release for another type, reselection). Only here, the bundled language files
are also checked for complete, brand-free Android USB setting texts.

The Android USB controller checks (`AndroidUsbControllerChecks.cs`) drive the production
`AndroidUsbControllerDevice` against `FakeJavaUsb`, a simulation of the generic Java
transport that writes batches in the production format: no JNI before the first update,
the candidate rules installed with the session, one `pollUsb()` per frame for the three
views, selection and the open plan per catalogue revision, permission and unsupported
statuses, Maimoller input and Dao output, gaps, closed ingress and focus return, a bare
rebind versus a physical reattachment, stale handles, rejected output retried after its
delay, lamp failures that keep input, the onii-mai touch stream, IO4 and keyboard mode,
the managed acknowledged LED worker (handshake, frames, a silent board, reopening, and a
pause and resume) pumped on a simulated clock, a malformed IO4 report failing its channel,
the dashboard diagnostics (live token only, every sensor, P1 at slot 9, replay and
renewal), live installation in `GameDeviceManager`, and the JSON documents both languages
exchange. `Assets/Tests/EditMode/Game/IO/AndroidUsbControllerTests.cs` holds the
corresponding NUnit EditMode tests with `FakeJavaUsbTransport.cs`.

The recovery checks (`AndroidUsbRecoveryChecks.cs`) cover the session handoff and failure
paths: a binding Java kept for an earlier managed consumer opened again instead of leaving
the new device without a driver, the first onii-mai binding awaiting neutral through a bare
`RESET` while Dao keeps its behavior, a held touch that only expired never arming input
before it reports neutral, lost records seeding the held state without a click (also across
an empty batch), the authoritative key state after a key overflow, including the golden
96-byte batch Java writes for 129 key events (the 60-byte batch header, a 32-byte record
header and a 4-byte key mask), seeding a key held without a click in the
recovery batch itself, a failed first open of the LED port retried on its backoff with
`IsLedConnected` false while only the ceiling HID is open, also for a controller without
the LED CDC interfaces, ring and ceiling lighting expiring by the game's renewal time, a red
ring frame never committed after it expired while 300 ms ACKs delay its commands, an output
worker whose address two pause and resume handle changes retired replaced from the newest
handle, an output worker that stops in under 10 ms while it blocks in Java and then
detaches, exact dashboard capture deadlines that follow every capture, and center clicks
saturating at 255.
`Assets/Tests/EditMode/Game/IO/AndroidUsbRecoveryTests.cs` holds the NUnit EditMode tests.

The unplug checks (`AndroidUsbUnplugChecks.cs`) cover the final batch Java delivers for a
binding that ended before Unity polled: a complete A1 tap queued right before a Maimoller
unplug still counts once while nothing stays held and the ended binding reports
disconnected, a press held at the unplug is counted and released in the same frame, a
reattachment afterwards keeps its own neutral gate, the onii-mai's final touch and IO4 taps,
and which presses the controller saw after a release (a press after a neutral report, also
one the neutral gate armed on in the same batch) versus a press it saw first.


Expected result: `IO_VALIDATION_PASSED` with an assertion count. Physical device
discovery, native USB/HID/serial driver cancellation, mobile keyboard/gamepad
readers, screen-to-sensor geometry, and Unity lifecycle still require integration
checks with the corresponding hardware.
