package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.nio.charset.StandardCharsets;

/**
 * The onii-mai controller: a composite device whose IF0 is a SEGA IO4 board ({@code I/O CONTROL BD;15257;...}), IF1 a
 * keyboard, and whose named CDC interfaces carry touch ({@code onii-mai Touch}), lighting ({@code onii-mai LED}) and a
 * configuration command channel that this app does not use. The NFC interface is ignored. In IO4 mode the keyboard
 * interface stays unclaimed and keeps working as an ordinary Android keyboard.
 */
final class OniimaiProfile extends ControllerProfile {
    /** The profile identifier. */
    static final String ID = "oniimai";
    /** The vendor ID of the observed IO4-mode controller. */
    static final int VENDOR_ID = 3235;
    /** The product ID of the observed IO4-mode controller. */
    static final int PRODUCT_ID = 33;
    /** The touch stream baud rate. */
    static final int TOUCH_BAUD = 9600;
    /** The LED board baud rate. */
    static final int LED_BAUD = 115200;
    /** The LED board node address. */
    static final int LED_NODE = 17;
    /** The first LED index of the ring. */
    static final int LED_BASE = 0;
    /** The LED brightness in percent. */
    static final int LED_BRIGHTNESS = 100;
    /** The IO4 button bank of player 1. */
    static final int IO4_BANK = 0;
    /** The command that restarts the touch stream. */
    static final byte[] TOUCH_START = "{HALT}{RSET}{STAT}".getBytes(StandardCharsets.US_ASCII);
    /** The command that stops the touch stream. */
    static final byte[] TOUCH_STOP = "{HALT}".getBytes(StandardCharsets.US_ASCII);

    /** No role. */
    static final int NONE = -1;
    /** The IO4 HID interface identity shared by SEGA IO4 boards. */
    private static final String IO4_IDENTITY = "i/o control bd;15257;";

    @Override
    String id() {
        return ID;
    }

    @Override
    boolean candidate(UsbDeviceDescriptor descriptor) {
        if (descriptor.vendorId == VENDOR_ID && descriptor.productId == PRODUCT_ID) {
            return true;
        }
        if (named(descriptor.product)) {
            return true;
        }
        for (InterfaceDescriptor descriptorInterface : descriptor.interfaces) {
            if (named(descriptorInterface.name)) {
                return true;
            }
        }
        return false;
    }

    @Override
    ControllerMatch match(UsbDeviceDescriptor descriptor) {
        if (!candidate(descriptor)) {
            return ControllerMatch.NONE;
        }
        ControllerMatch verified = verify(descriptor);
        if (verified.kind != ControllerMatch.UNSUPPORTED || descriptor.permitted) {
            return verified;
        }
        // Before the permission Android may know only some of the strings, or none: a candidate that cannot be verified
        // yet awaits the permission, and is verified with its complete descriptors afterwards.
        return ControllerMatch.PERMISSION;
    }

    /**
     * Verifies a candidate with the strings and interfaces its descriptor holds.
     *
     * @param descriptor The candidate device.
     * @return A match, an ambiguity, or {@link ControllerMatch#NONE} when the descriptor does not prove an onii-mai
     *         controller, which may only mean that strings are still missing before the permission.
     */
    private static ControllerMatch verify(UsbDeviceDescriptor descriptor) {
        InterfaceDescriptor touch = null;
        InterfaceDescriptor io4 = null;
        InterfaceDescriptor led = null;
        InterfaceDescriptor keyboard = null;
        boolean evidence = named(descriptor.product);
        for (InterfaceDescriptor candidate : descriptor.interfaces) {
            if (named(candidate.name)) {
                evidence = true;
            }
            int role = role(candidate);
            if (role == NONE) {
                continue;
            }
            if (role == ControllerBinding.ROLE_TOUCH) {
                if (touch != null) {
                    return ControllerMatch.AMBIGUITY;
                }
                touch = candidate;
            }
            else if (role == ControllerBinding.ROLE_IO4) {
                if (io4 != null) {
                    return ControllerMatch.AMBIGUITY;
                }
                io4 = candidate;
            }
            else if (role == ControllerBinding.ROLE_LED) {
                if (led != null) {
                    return ControllerMatch.AMBIGUITY;
                }
                led = candidate;
            }
            else if (role == ControllerBinding.ROLE_KEYBOARD) {
                if (keyboard != null) {
                    return ControllerMatch.AMBIGUITY;
                }
                keyboard = candidate;
            }
        }
        // A bare SEGA IO4 identity is shared by unrelated boards: require onii-mai evidence and its touch stream.
        if (!evidence || touch == null) {
            return ControllerMatch.NONE;
        }
        if (!validCdc(descriptor, touch) || (led != null && !validCdc(descriptor, led))) {
            return ControllerMatch.NONE;
        }
        if (io4 != null && io4.endpoint(EndpointDescriptor.TYPE_INTERRUPT, true) == null) {
            return ControllerMatch.NONE;
        }
        if (descriptor.vendorId == VENDOR_ID && descriptor.productId == PRODUCT_ID && !composite(descriptor)) {
            return ControllerMatch.NONE;
        }
        ControllerBinding binding = new ControllerBinding(ID, descriptor).with(ControllerBinding.ROLE_TOUCH, touch);
        if (io4 != null) {
            binding.with(ControllerBinding.ROLE_IO4, io4);
        }
        else if (keyboard != null) {
            binding.with(ControllerBinding.ROLE_KEYBOARD, keyboard);
        }
        if (led != null) {
            binding.with(ControllerBinding.ROLE_LED, led);
        }
        return ControllerMatch.of(binding);
    }

    /**
     * Returns whether an IO4-mode device has the onii-mai composite layout: IF0 is the SEGA IO4 board and IF1 the
     * controller keyboard.
     *
     * @param descriptor The device.
     * @return True when both interfaces are present once and have those roles.
     */
    private static boolean composite(UsbDeviceDescriptor descriptor) {
        java.util.List<InterfaceDescriptor> first = descriptor.byId(0);
        java.util.List<InterfaceDescriptor> second = descriptor.byId(1);
        return first.size() == 1 && role(first.get(0)) == ControllerBinding.ROLE_IO4
                && second.size() == 1 && role(second.get(0)) == ControllerBinding.ROLE_KEYBOARD;
    }

    /**
     * Returns the role of one interface from its class and name. The command and NFC interfaces have no role.
     *
     * @param descriptor The interface.
     * @return A {@link ControllerBinding} role, or {@link #NONE}.
     */
    static int role(InterfaceDescriptor descriptor) {
        if (descriptor.alternateSetting != 0) {
            return NONE;
        }
        String name = descriptor.normalizedName();
        if (descriptor.isHid()) {
            if (name.startsWith(IO4_IDENTITY)) {
                return ControllerBinding.ROLE_IO4;
            }
            if (!named(name)) {
                return NONE;
            }
            if (name.endsWith(" io4") || name.endsWith(" io4 hid")) {
                return ControllerBinding.ROLE_IO4;
            }
            if (name.endsWith(" keyboard")) {
                return ControllerBinding.ROLE_KEYBOARD;
            }
            return NONE;
        }
        if (!descriptor.isCdcControl() || !named(name)) {
            return NONE;
        }
        if (name.endsWith(" touch")) {
            return ControllerBinding.ROLE_TOUCH;
        }
        if (name.endsWith(" led")) {
            return ControllerBinding.ROLE_LED;
        }
        return NONE;
    }

    /**
     * Returns whether a string names an onii-mai firmware interface or product.
     *
     * @param value The string, or null.
     * @return True when it starts with {@code onii-mai } or {@code oniimai }, ignoring case and outer spaces.
     */
    static boolean named(String value) {
        if (value == null) {
            return false;
        }
        String name = value.trim().toLowerCase(java.util.Locale.ROOT);
        return name.startsWith("onii-mai ") || name.startsWith("oniimai ");
    }

    /**
     * Validates the CDC data interface of a control interface: class 10 with one bulk IN and one bulk OUT endpoint.
     *
     * @param device The device.
     * @param control The CDC control interface.
     * @return True when the data interface is unambiguous and valid.
     */
    private static boolean validCdc(UsbDeviceDescriptor device, InterfaceDescriptor control) {
        int dataId = control.cdcDataInterface >= 0 ? control.cdcDataInterface : control.id + 1;
        java.util.List<InterfaceDescriptor> data = device.byId(dataId);
        if (data.size() != 1) {
            return false;
        }
        InterfaceDescriptor candidate = data.get(0);
        return candidate.interfaceClass == InterfaceDescriptor.CLASS_CDC_DATA
                && candidate.endpoint(EndpointDescriptor.TYPE_BULK, true) != null
                && candidate.endpoint(EndpointDescriptor.TYPE_BULK, false) != null;
    }

    @Override
    ControllerConnection open(ControllerBinding binding, UsbTransports transports, ControllerSink sink)
            throws IOException {
        Connection connection = new Connection(binding, transports, sink);
        try {
            connection.open();
        }
        catch (IOException | RuntimeException error) {
            connection.close();
            throw error;
        }
        return connection;
    }

    /** The open transports of one onii-mai controller. */
    private static final class Connection extends ControllerConnection {
        /** The binding. */
        private final ControllerBinding binding;
        /** The transport factory. */
        private final UsbTransports transports;
        /** The input sink. */
        private final ControllerSink sink;
        /** The touch stream, or null. */
        private volatile UsbIo.Cdc touch;
        /** The IO4 handle, or null. */
        private volatile UsbIo.Hid io4;
        /** The LED board worker, or null. */
        private volatile LedOutput leds;
        /** The IO4 ceiling light worker, or null. */
        private volatile CeilingOutput ceiling;
        /** Whether {@link #close()} ran. */
        private volatile boolean closed;

        /**
         * Creates the connection.
         *
         * @param binding The binding.
         * @param transports The transport factory.
         * @param sink The input sink.
         */
        Connection(ControllerBinding binding, UsbTransports transports, ControllerSink sink) {
            this.binding = binding;
            this.transports = transports;
            this.sink = sink;
        }

        /**
         * Opens touch, IO4 and lighting. A lighting failure keeps input running and retries on its own.
         *
         * @throws IOException An input transport could not be opened.
         */
        void open() throws IOException {
            InterfaceDescriptor touchInterface = binding.role(ControllerBinding.ROLE_TOUCH);
            UsbIo.Cdc touchPort = new UsbIo.Cdc(transports.manager, transports.port(touchInterface, "touch"), TOUCH_BAUD);
            touch = touchPort;
            Protocol.TouchParser parser = new Protocol.TouchParser(pressed -> {
                long mask = 0;
                for (int i = 0; i < 34; i++) {
                    if (pressed[i]) {
                        mask |= 1L << i;
                    }
                }
                sink.touch(mask);
            });
            touchPort.start(parser::feed, sink::inputFailed);
            touchPort.write(TOUCH_START);
            if (binding.has(ControllerBinding.ROLE_IO4)) {
                InterfaceDescriptor io4Interface = binding.role(ControllerBinding.ROLE_IO4);
                io4 = new UsbIo.Hid(transports.manager, transports.port(io4Interface, "io4"), (data, length) -> {
                    try {
                        boolean[] bits = Protocol.io4(data, IO4_BANK);
                        int mask = 0;
                        for (int i = 0; i < 8; i++) {
                            if (bits[i]) {
                                mask |= 1 << i;
                            }
                        }
                        if (Protocol.io4P1(data)) {
                            mask |= 256;
                        }
                        sink.buttons(mask);
                    }
                    catch (IllegalArgumentException malformed) {
                        sink.inputFailed("IO4 report of " + length + " bytes");
                    }
                }, sink::inputFailed);
                ceiling = new CeilingOutput(() -> closed ? null : io4);
                ceiling.settings(true, LED_BRIGHTNESS);
            }
            if (binding.has(ControllerBinding.ROLE_LED)) {
                LedOutput output = new LedOutput(transports.manager);
                output.settings(LED_BRIGHTNESS, 0, false, false);
                output.start(transports.port(binding.role(ControllerBinding.ROLE_LED), "led"), LED_NODE, LED_BASE);
                leds = output;
            }
        }

        @Override
        boolean touchStream() {
            return true;
        }

        @Override
        boolean buttonStream() {
            return binding.has(ControllerBinding.ROLE_IO4);
        }

        @Override
        boolean keyboardButtons() {
            return binding.has(ControllerBinding.ROLE_KEYBOARD);
        }

        @Override
        boolean lights(int[] rgb) {
            boolean accepted = false;
            LedOutput output = leds;
            if (output != null) {
                output.submit(rgb);
                accepted = output.ready();
            }
            CeilingOutput light = ceiling;
            if (light != null) {
                light.submit(rgb);
                accepted |= light.ready();
            }
            return accepted;
        }

        @Override
        boolean lightsConnected() {
            LedOutput output = leds;
            return output != null && output.running() && !output.failed();
        }

        @Override
        boolean lightsFailed() {
            LedOutput output = leds;
            CeilingOutput light = ceiling;
            return (output != null && output.failed()) || (light != null && light.state() == 3);
        }

        @Override
        void foreground(boolean foreground) {
            LedOutput output = leds;
            if (output != null) {
                output.foreground(foreground);
            }
            CeilingOutput light = ceiling;
            if (light != null) {
                light.foreground(foreground);
            }
        }

        @Override
        void close() {
            if (closed) {
                return;
            }
            closed = true;
            LedOutput output = leds;
            if (output != null) {
                output.destroy();
            }
            CeilingOutput light = ceiling;
            if (light != null) {
                light.destroy();
            }
            UsbIo.Cdc port = touch;
            if (port != null) {
                try {
                    port.write(TOUCH_STOP);
                }
                catch (IOException | RuntimeException ignored) {
                    // The touch board may already be gone.
                }
                port.close();
            }
            UsbIo.Hid hid = io4;
            if (hid != null) {
                try {
                    hid.writeCeiling(0);
                }
                catch (IOException | RuntimeException ignored) {
                    // The IO4 board may already be gone.
                }
                hid.close();
            }
        }
    }
}
