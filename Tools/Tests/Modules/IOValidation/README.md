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

Expected result: `IO_VALIDATION_PASSED` with an assertion count. Physical device
discovery, native USB/HID/serial driver cancellation, mobile keyboard/gamepad
readers, screen-to-sensor geometry, and Unity lifecycle still require integration
checks with the corresponding hardware.
