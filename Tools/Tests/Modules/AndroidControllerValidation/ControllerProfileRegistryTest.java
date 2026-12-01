package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;

/**
 * Checks controller profile recognition with plain descriptor fixtures: the onii-mai composite device (IF0 IO4, IF1
 * keyboard, named CDC touch/LED/command with their data interfaces, NFC), Maimoller HID report layouts, wrong IDs,
 * an unrelated IO4 board, missing strings before permission, duplicate interfaces and two attached controllers.
 */
public final class ControllerProfileRegistryTest {
    private static int checks;

    private static HidReportInfo tiny() {
        return HidReportInfo.parse(new byte[]{0x75, 0x08, (byte) 0x95, 0x04, (byte) 0x81, 0x02});
    }

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    private static EndpointDescriptor in(int type) {
        return new EndpointDescriptor(0x81, type, true, 64);
    }

    private static EndpointDescriptor out(int type) {
        return new EndpointDescriptor(0x01, type, false, 64);
    }

    private static InterfaceDescriptor hid(int id, String name, HidReportInfo reports, EndpointDescriptor... endpoints) {
        return new InterfaceDescriptor(id, 0, InterfaceDescriptor.CLASS_HID, 0, name, -1, reports, Arrays.asList(endpoints));
    }

    private static InterfaceDescriptor cdc(int id, String name, int data) {
        return new InterfaceDescriptor(id, 0, InterfaceDescriptor.CLASS_CDC, InterfaceDescriptor.SUBCLASS_ACM, name, data,
                null, Collections.singletonList(in(EndpointDescriptor.TYPE_INTERRUPT)));
    }

    private static InterfaceDescriptor data(int id) {
        return new InterfaceDescriptor(id, 0, InterfaceDescriptor.CLASS_CDC_DATA, 0, null, -1, null,
                Arrays.asList(in(EndpointDescriptor.TYPE_BULK), out(EndpointDescriptor.TYPE_BULK)));
    }

    /** The recorded onii-mai controller: SEGA, "onii-mai controller", IO4-mode 3235:33. */
    private static List<InterfaceDescriptor> oniimaiInterfaces(boolean names) {
        List<InterfaceDescriptor> list = new ArrayList<>();
        list.add(hid(0, names ? "I/O CONTROL BD;15257;01;90;1831;6679A;00;GOUT=14_ADIN=8,E_ROTIN=4_COININ=2_SWIN=2,E_UQ1=41,6;" : null,
                null, in(EndpointDescriptor.TYPE_INTERRUPT), out(EndpointDescriptor.TYPE_INTERRUPT)));
        list.add(hid(1, names ? "onii-mai Keyboard" : null, null, in(EndpointDescriptor.TYPE_INTERRUPT)));
        list.add(hid(2, names ? "onii-mai NFC" : null, null, in(EndpointDescriptor.TYPE_INTERRUPT)));
        list.add(cdc(3, names ? "onii-mai Touch" : null, 4));
        list.add(data(4));
        list.add(cdc(5, names ? "onii-mai LED" : null, 6));
        list.add(data(6));
        list.add(cdc(7, names ? "onii-mai Command" : null, 8));
        list.add(data(8));
        return list;
    }

    private static UsbDeviceDescriptor oniimai(String path, boolean permitted, boolean names) {
        return new UsbDeviceDescriptor(path, 3235, 33, permitted ? "SEGA" : null, permitted ? "onii-mai controller" : null,
                permitted, oniimaiInterfaces(names));
    }

    /** A Dao report descriptor: report ID 1 with an 8-byte input and a 25-byte output payload when numbered. */
    private static byte[] daoReportDescriptor(boolean numbered) {
        List<Integer> bytes = new ArrayList<>(Arrays.asList(0x05, 0x01, 0x09, 0x05, 0xA1, 0x01));
        if (numbered) {
            bytes.addAll(Arrays.asList(0x85, 0x01));
        }
        bytes.addAll(Arrays.asList(0x75, 0x08, 0x95, 0x07, 0x81, 0x02));
        bytes.addAll(Arrays.asList(0x75, 0x08, 0x95, 0x19, 0x91, 0x02));
        bytes.add(0xC0);
        byte[] result = new byte[bytes.size()];
        for (int i = 0; i < result.length; i++) {
            result[i] = (byte) (int) bytes.get(i);
        }
        return result;
    }

    private static UsbDeviceDescriptor maimoller(String path, boolean permitted, InterfaceDescriptor... interfaces) {
        return new UsbDeviceDescriptor(path, 0x0E8F, 0x1224, null, null, permitted, Arrays.asList(interfaces));
    }

    public static void main(String[] args) {
        ControllerProfileRegistry registry = ControllerProfileRegistry.createDefault();

        // onii-mai: IF0 IO4, IF1 keyboard left unclaimed, named touch and LED CDC with their data interfaces.
        ControllerMatch match = registry.match(oniimai("/dev/bus/usb/001/004", true, true));
        check(match.kind == ControllerMatch.MATCH && match.binding.profileId.equals(OniimaiProfile.ID), "onii-mai matches");
        check(match.binding.role(ControllerBinding.ROLE_IO4).id == 0, "IF0 is the IO4 button board");
        check(!match.binding.has(ControllerBinding.ROLE_KEYBOARD), "IF1 keyboard stays unclaimed in IO4 mode");
        check(match.binding.role(ControllerBinding.ROLE_TOUCH).id == 3, "named touch CDC control interface");
        check(match.binding.role(ControllerBinding.ROLE_LED).id == 5, "named LED CDC control interface");
        check(!match.binding.has(ControllerBinding.ROLE_RAW_HID), "NFC and command interfaces have no role");

        // Keyboard mode: without IO4, the controller keyboard supplies buttons.
        List<InterfaceDescriptor> keyboardMode = oniimaiInterfaces(true);
        keyboardMode.remove(0);
        match = registry.match(new UsbDeviceDescriptor("/dev/k", 3235, 34, "SEGA", "onii-mai controller", true, keyboardMode));
        check(match.kind == ControllerMatch.MATCH && match.binding.has(ControllerBinding.ROLE_KEYBOARD)
                && !match.binding.has(ControllerBinding.ROLE_IO4), "keyboard button mode without IO4");

        // Strings before permission: the numeric pair is a candidate awaiting permission.
        UsbDeviceDescriptor unnamed = oniimai("/dev/bus/usb/001/004", false, false);
        check(registry.candidate(unnamed), "3235:33 is prefiltered before permission");
        check(registry.match(unnamed).kind == ControllerMatch.AWAITING_PERMISSION, "missing strings await the permission");
        check(registry.unmatchedStatus(Collections.singletonList(unnamed)) == ControllerStatus.PERMISSION_REQUIRED,
                "awaiting permission is reported");
        // Android's cached interface names may already identify it without permission.
        check(registry.match(oniimai("/dev/bus/usb/001/004", false, true)).kind == ControllerMatch.MATCH,
                "cached interface names identify the controller before device strings");
        // Android may cache only some interface names before the permission: such a candidate awaits the permission
        // instead of being rejected, and is verified with the complete descriptors afterwards.
        List<InterfaceDescriptor> partial = oniimaiInterfaces(false);
        partial.set(0, oniimaiInterfaces(true).get(0));
        UsbDeviceDescriptor partiallyNamed = new UsbDeviceDescriptor("/dev/p", 3235, 33, null, null, false, partial);
        check(registry.match(partiallyNamed).kind == ControllerMatch.AWAITING_PERMISSION,
                "only the IO4 name before the permission awaits the permission");
        List<InterfaceDescriptor> noTouchName = oniimaiInterfaces(true);
        noTouchName.set(3, cdc(3, null, 4));
        check(registry.match(new UsbDeviceDescriptor("/dev/p", 3235, 33, null, null, false, noTouchName)).kind
                == ControllerMatch.AWAITING_PERMISSION, "a missing touch name before the permission awaits the permission");
        check(registry.unmatchedStatus(Collections.singletonList(partiallyNamed)) == ControllerStatus.PERMISSION_REQUIRED,
                "a partially named candidate asks for the permission");
        check(registry.match(oniimai("/dev/p", true, true)).kind == ControllerMatch.MATCH,
                "after the permission the complete composite descriptors match");
        check(registry.match(new UsbDeviceDescriptor("/dev/p", 3235, 33, "SEGA", "onii-mai controller", true, noTouchName)).kind
                == ControllerMatch.UNSUPPORTED, "after the permission a missing touch interface is rejected");
        List<InterfaceDescriptor> noKeyboard = oniimaiInterfaces(true);
        noKeyboard.set(1, hid(1, "Other HID", null, in(EndpointDescriptor.TYPE_INTERRUPT)));
        check(registry.match(new UsbDeviceDescriptor("/dev/p", 3235, 33, "SEGA", "onii-mai controller", true, noKeyboard)).kind
                == ControllerMatch.UNSUPPORTED, "after the permission IF1 must be the controller keyboard");
        List<InterfaceDescriptor> noIo4 = oniimaiInterfaces(true);
        noIo4.set(0, hid(0, "onii-mai NFC 2", null, in(EndpointDescriptor.TYPE_INTERRUPT)));
        check(registry.match(new UsbDeviceDescriptor("/dev/p", 3235, 33, "SEGA", "onii-mai controller", true, noIo4)).kind
                == ControllerMatch.UNSUPPORTED, "after the permission IF0 must be the SEGA IO4 board");
        check(registry.match(new UsbDeviceDescriptor("/dev/p", 3235, 33, "SEGA", "onii-mai controller", false, noIo4)).kind
                == ControllerMatch.AWAITING_PERMISSION, "an unverifiable layout before the permission still awaits it");

        // A genuine unrelated IO4 board shares the IO4 identity but has no onii-mai evidence.
        UsbDeviceDescriptor io4Only = new UsbDeviceDescriptor("/dev/io4", 0x0CA3, 0x0021, "SEGA", "I/O CONTROL BD", true,
                Collections.singletonList(hid(0, "I/O CONTROL BD;15257;01;90;1831;6679A;00;", null,
                        in(EndpointDescriptor.TYPE_INTERRUPT))));
        // 0x0CA3:0x0021 is 3235:33, the SEGA IO4 identity the onii-mai controller shares: inspected, then rejected.
        check(registry.candidate(io4Only), "the shared IO4 pair is inspected");
        check(registry.match(io4Only).kind == ControllerMatch.UNSUPPORTED, "an unrelated IO4 board is unsupported");
        check(registry.unmatchedStatus(Collections.singletonList(io4Only)) == ControllerStatus.UNSUPPORTED_DEVICE,
                "an inspected but unsupported device is reported");
        UsbDeviceDescriptor otherIo4 = new UsbDeviceDescriptor("/dev/io4c", 0x0CA3, 0x0022, "SEGA", "I/O CONTROL BD", true,
                io4Only.interfaces);
        check(!registry.candidate(otherIo4) && registry.match(otherIo4).kind == ControllerMatch.UNSUPPORTED,
                "another IO4 product ID is never opened");
        UsbDeviceDescriptor io4SamePair = new UsbDeviceDescriptor("/dev/io4b", 3235, 33, "SEGA", "I/O CONTROL BD", true,
                Collections.singletonList(hid(0, "I/O CONTROL BD;15257;01;", null, in(EndpointDescriptor.TYPE_INTERRUPT))));
        check(registry.match(io4SamePair).kind == ControllerMatch.UNSUPPORTED,
                "the shared numeric pair alone does not identify an onii-mai controller");

        // Wrong VID/PID without onii-mai names is never inspected.
        UsbDeviceDescriptor keyboardDevice = new UsbDeviceDescriptor("/dev/kbd", 0x046D, 0xC31C, "Logitech", "Keyboard", true,
                Collections.singletonList(hid(0, "Keyboard", null, in(EndpointDescriptor.TYPE_INTERRUPT))));
        check(!registry.candidate(keyboardDevice) && registry.match(keyboardDevice).kind == ControllerMatch.UNSUPPORTED,
                "an unrelated device is unsupported");
        check(registry.unmatchedStatus(Collections.singletonList(keyboardDevice)) == ControllerStatus.WAITING_FOR_CONTROLLER,
                "unrelated devices do not change the waiting status");

        // CDC control/data validation.
        List<InterfaceDescriptor> broken = oniimaiInterfaces(true);
        broken.set(4, hid(4, null, null, in(EndpointDescriptor.TYPE_INTERRUPT)));
        check(registry.match(new UsbDeviceDescriptor("/dev/b", 3235, 33, "SEGA", "onii-mai controller", true, broken)).kind
                == ControllerMatch.UNSUPPORTED, "a touch CDC without a class-10 data interface is rejected");
        List<InterfaceDescriptor> noUnion = oniimaiInterfaces(true);
        noUnion.set(3, cdc(3, "onii-mai Touch", -1));
        check(registry.match(new UsbDeviceDescriptor("/dev/u", 3235, 33, "SEGA", "onii-mai controller", true, noUnion)).kind
                == ControllerMatch.MATCH, "without a union descriptor the next interface is the data interface");

        // Duplicate interfaces are ambiguous.
        List<InterfaceDescriptor> duplicate = oniimaiInterfaces(true);
        duplicate.add(cdc(9, "onii-mai Touch", 10));
        duplicate.add(data(10));
        UsbDeviceDescriptor ambiguous = new UsbDeviceDescriptor("/dev/d", 3235, 33, "SEGA", "onii-mai controller", true, duplicate);
        check(registry.match(ambiguous).kind == ControllerMatch.AMBIGUOUS, "duplicate touch interfaces are ambiguous");
        check(registry.unmatchedStatus(Collections.singletonList(ambiguous)) == ControllerStatus.AMBIGUOUS_DEVICE,
                "ambiguity is reported");

        // Role detection keeps the former name rules.
        check(OniimaiProfile.role(hid(0, "  ONII-MAI io4 HID ", null)) == ControllerBinding.ROLE_IO4, "named IO4 HID");
        check(OniimaiProfile.role(hid(0, "oniimai io4", null)) == ControllerBinding.ROLE_IO4, "alternate spelling");
        check(OniimaiProfile.role(cdc(1, "onii-mai command", 2)) == OniimaiProfile.NONE, "command channel unused");
        check(OniimaiProfile.role(hid(0, "other io4", null)) == OniimaiProfile.NONE, "other vendors' IO4 names");
        check(OniimaiProfile.role(cdc(1, "CDC-ACM IF1", 2)) == OniimaiProfile.NONE, "generic CDC names");
        InterfaceDescriptor alternate = new InterfaceDescriptor(3, 1, InterfaceDescriptor.CLASS_CDC,
                InterfaceDescriptor.SUBCLASS_ACM, "onii-mai Touch", 4, null, Collections.emptyList());
        check(OniimaiProfile.role(alternate) == OniimaiProfile.NONE, "alternate settings are ignored");

        // HID report layouts.
        HidReportInfo numbered = HidReportInfo.parse(daoReportDescriptor(true));
        check(numbered != null && numbered.numbered && numbered.inputSizes.get(1) == 7 && numbered.outputSizes.get(1) == 25,
                "numbered Dao report layout");
        check(numbered.firstOutputReportId() == 1 && numbered.maxOutputReportLength() == 26
                && numbered.maxInputReportLength() == 8, "HidSharp-style lengths include the report-ID slot");
        HidReportInfo unnumbered = HidReportInfo.parse(daoReportDescriptor(false));
        check(unnumbered != null && !unnumbered.numbered && unnumbered.inputSizes.get(0) == 7
                && unnumbered.firstOutputReportId() == 0, "unnumbered Dao report layout");
        check(HidReportInfo.parse(new byte[]{0x75}) == null && HidReportInfo.parse(new byte[0]) == null,
                "malformed report descriptors are rejected");
        check(HidReportInfo.parse(new byte[]{(byte) 0xA4, 0x75, 0x08, (byte) 0x95, 0x10, (byte) 0x81, 0x02, (byte) 0xB4,
                (byte) 0x81, 0x02}).inputSizes.get(0) == 16, "push and pop restore the global state");

        // Maimoller: the Dao pair plus a compatible HID report descriptor.
        InterfaceDescriptor dao = hid(0, null, numbered, in(EndpointDescriptor.TYPE_INTERRUPT), out(EndpointDescriptor.TYPE_INTERRUPT));
        match = registry.match(maimoller("/dev/m", true, dao));
        check(match.kind == ControllerMatch.MATCH && match.binding.profileId.equals(MaimollerProfile.ID)
                && match.binding.role(ControllerBinding.ROLE_RAW_HID) == dao, "Maimoller matches its HID interface");
        check(MaimollerProfile.acceptsOutput(dao), "Maimoller accepts LED output reports");
        check(MaimollerProfile.outputReportId(dao) == 1, "Maimoller LED frames use the descriptor's output report ID");
        check(MaimollerProfile.outputReportId(hid(0, null, tiny(), in(EndpointDescriptor.TYPE_INTERRUPT))) == -1,
                "a descriptor without a large output report accepts no LED frame");
        byte[] unity = new byte[26];
        unity[1] = 7; unity[25] = 9;
        byte[] sized = MaimollerProfile.sizeOutput(unity, 1, 25);
        check(sized.length == 26 && sized[0] == 1 && sized[1] == 7 && sized[25] == 9, "Unity LED frames take the numbered ID");
        sized = MaimollerProfile.sizeOutput(unity, 0, 30);
        check(sized.length == 31 && sized[0] == 0 && sized[25] == 9 && sized[30] == 0, "longer output reports are zero padded");
        sized = MaimollerProfile.sizeOutput(unity, 0, 25);
        check(sized.length == 26 && sized[25] == 9, "exact output reports keep the cabinet brightness");
        check(registry.match(maimoller("/dev/m", false, hid(0, null, null, in(EndpointDescriptor.TYPE_INTERRUPT)))).kind
                == ControllerMatch.AWAITING_PERMISSION, "report descriptors need the permission");
        HidReportInfo tiny = HidReportInfo.parse(new byte[]{0x75, 0x08, (byte) 0x95, 0x04, (byte) 0x81, 0x02});
        check(registry.match(maimoller("/dev/m", true, hid(0, null, tiny, in(EndpointDescriptor.TYPE_INTERRUPT)))).kind
                == ControllerMatch.UNSUPPORTED, "an incompatible report layout is rejected");
        check(registry.match(maimoller("/dev/m", true, hid(0, null, numbered))).kind == ControllerMatch.UNSUPPORTED,
                "a HID interface without an interrupt IN endpoint is rejected");
        InterfaceDescriptor second = hid(1, null, unnumbered, in(EndpointDescriptor.TYPE_INTERRUPT));
        check(registry.match(maimoller("/dev/m", true, dao, second)).kind == ControllerMatch.AMBIGUOUS,
                "two compatible HID interfaces are ambiguous");
        check(registry.match(new UsbDeviceDescriptor("/dev/x", 0x0E8F, 0x1225, null, null, true,
                Collections.singletonList(dao))).kind == ControllerMatch.UNSUPPORTED, "wrong product ID");
        check(registry.match(new UsbDeviceDescriptor("/dev/x", 0x0E8E, 0x1224, null, null, true,
                Collections.singletonList(dao))).kind == ControllerMatch.UNSUPPORTED, "wrong vendor ID");

        // Two attached controllers: the current one is kept; otherwise the lowest device path wins.
        UsbDeviceDescriptor first = oniimai("/dev/bus/usb/001/004", true, true);
        UsbDeviceDescriptor other = maimoller("/dev/bus/usb/001/002", true, dao);
        List<UsbDeviceDescriptor> both = Arrays.asList(first, other);
        check(registry.select(both, null).device == other, "deterministic choice by device path");
        check(registry.select(both, first.deviceName).device == first, "the current controller is kept");
        check(registry.select(Collections.singletonList(io4Only), null) == null, "nothing matching selects nothing");

        // Review case M6: a fully identifiable device the user denied at /dev/a never hides an already granted
        // supported device at /dev/b.
        UsbDeviceDescriptor deniedA = oniimai("/dev/a", false, true);
        UsbDeviceDescriptor grantedB = maimoller("/dev/b", true, dao);
        List<UsbDeviceDescriptor> attachedAB = Arrays.asList(deniedA, grantedB);
        check(registry.match(deniedA).kind == ControllerMatch.MATCH && registry.select(attachedAB, null).device == deniedA,
                "the identifiable denied device sorts first");
        ControllerBinding chosen = registry.select(UsbRecovery.selectable(attachedAB, Collections.singleton("/dev/a")), null);
        check(chosen != null && chosen.device == grantedB && chosen.device.permitted,
                "the granted device is selected once the denied one is skipped");
        check(UsbRecovery.selectable(attachedAB, Collections.emptySet()).size() == 2,
                "nothing is skipped without a denial");
        check(registry.profile(OniimaiProfile.ID) != null && registry.profile("maipico") == null,
                "maipico is not implemented");

        System.out.println("PASS: " + checks + " controller profile checks");
    }
}
