package net.majdata.majdataplay.androidcontroller;

import java.util.List;
import java.util.Set;

/** Checks USB detach filtering, permission bookkeeping, and the generation-scoped input retry. */
public final class UsbRecoveryTest {
    private static int checks;
    private static void check(boolean ok, String message) { checks++; if (!ok) throw new AssertionError(message + " (#" + checks + ")"); }

    public static void main(String[] args) {
        // Detach filtering: only devices bound to input drop the inputs; an unnamed detach is reconciled.
        Set<String> bound = Set.of("/dev/bus/usb/001/002", "/dev/bus/usb/001/003");
        Set<String> allAttached = Set.of("/dev/bus/usb/001/002", "/dev/bus/usb/001/003", "/dev/bus/usb/001/009");
        check(!UsbRecovery.affects("/dev/bus/usb/001/009", bound, allAttached), "an unrelated device keeps the inputs");
        check(UsbRecovery.affects("/dev/bus/usb/001/003", bound, allAttached), "the IO4 device drops the inputs");
        check(!UsbRecovery.affects(null, bound, allAttached), "an unnamed detach with every bound device attached keeps the inputs");
        check(UsbRecovery.affects(null, bound, Set.of("/dev/bus/usb/001/002")), "an unnamed detach of a bound device drops the inputs");
        check(!UsbRecovery.affects("/dev/bus/usb/001/002", Set.of(), allAttached), "nothing bound, nothing to drop");

        // Permission bookkeeping: once per attachment, kept across unrelated detaches, reconciled on unnamed ones.
        UsbRecovery.PermissionRequests permissions = new UsbRecovery.PermissionRequests();
        String controller = "/dev/bus/usb/001/004", other = "/dev/bus/usb/001/007";
        check(permissions.mayAsk(controller), "a new attachment may be asked");
        int token = permissions.asked(controller);
        check(token != UsbRecovery.PermissionRequests.NO_REQUEST, "a request carries a token");
        check(permissions.pending() && !permissions.mayAsk(other), "one request at a time");
        permissions.detached(other, Set.of(controller));
        check(permissions.pending(), "an unrelated detach keeps the pending request");
        // Replies bound to another attachment or request change nothing, even when they name no device.
        check(permissions.replied(null, UsbRecovery.PermissionRequests.NO_REQUEST) == null && permissions.pending(),
                "a reply without a device or token does not clear the pending request");
        check(permissions.replied(null, token + 1) == null && permissions.pending(), "a reply with another token is stale");
        check(permissions.replied(other, token) == null && permissions.pending(), "a reply naming another device is stale");
        check(controller.equals(permissions.replied(controller, token)), "the reply to the outstanding request ends it");
        check(!permissions.pending() && !permissions.mayAsk(controller), "a denied device is not asked again during its attachment");
        check(permissions.replied(controller, token) == null, "a duplicate reply is ignored");
        check(permissions.mayAsk(other), "another device may still be asked");
        permissions.detached(null, Set.of(controller));
        check(!permissions.mayAsk(controller), "an unnamed detach keeps the entries of attached devices");
        permissions.detached(null, Set.of());
        check(permissions.mayAsk(controller), "a reattached device is asked again");
        int earlier = permissions.asked(controller);
        permissions.detached(controller, Set.of());
        check(!permissions.pending() && permissions.mayAsk(controller), "detaching the asked device clears its request");
        int reattached = permissions.asked(controller);
        check(reattached != earlier, "each request of a new attachment gets a new token");
        check(permissions.replied(controller, earlier) == null && permissions.pending(),
                "a late reply for the previous attachment does not answer the new request");
        check(controller.equals(permissions.replied(null, reattached)) && !permissions.pending(),
                "a reply with the current token answers even without a device");
        permissions.asked(other);
        permissions.reset();
        check(!permissions.pending() && permissions.mayAsk(other), "re-enabling forgets every request");

        // A denied candidate is skipped, so a second supported device can still be asked.
        List<String> needing = List.of(controller, other);
        check(other.equals(UsbRecovery.permissionCandidate(needing, Set.of(controller))), "the denied device is skipped");
        check(controller.equals(UsbRecovery.permissionCandidate(needing, Set.of())), "the preferred device is asked first");
        check(UsbRecovery.permissionCandidate(needing, Set.of(controller, other)) == null, "every candidate was denied");


        // Input retry backoff: 1, 2, 4, 8, 16, 30, 30 s; reset after a successful connection.
        UsbRecovery.InputRetry retry = new UsbRecovery.InputRetry();
        long[] expected = {1000, 2000, 4000, 8000, 16000, 30000, 30000};
        for (long delay : expected) check(retry.failed() == delay, "backoff " + delay);
        retry.reset();
        check(retry.failed() == UsbRecovery.FIRST_RETRY_MS, "reset after success");

        // Generation scope: a retry runs only for its own generation and while auto-connect may run.
        check(UsbRecovery.InputRetry.due(7, 7, true), "current generation retries");
        check(!UsbRecovery.InputRetry.due(7, 8, true), "a later connect/disconnect/detach cancels it");
        check(!UsbRecovery.InputRetry.due(7, 7, false), "disabled, paused, destroyed or detached");

        // Review race: a reader fails after the worker's last check but before it publishes connected = true.
        UsbRecovery.InputGeneration generation = new UsbRecovery.InputGeneration();
        int gen = generation.begin();
        check(generation.current(gen) && !generation.connected(), "a new connection starts disconnected");
        check(generation.fail(gen), "the reader failure ends the generation");
        check(!generation.fail(gen), "a second reader of the same generation reports nothing twice");
        check(!generation.publish(gen) && !generation.connected(), "the worker can no longer publish connected");
        int scheduled = gen + 1;
        check(UsbRecovery.InputRetry.due(scheduled, generation.get(), true) && !generation.connected(),
                "the retry scheduled by the failure runs and reconnects the closed transports");
        int next = generation.begin();
        check(generation.publish(next) && generation.connected(), "a healthy generation publishes connected");
        check(generation.fail(next) && !generation.connected(), "a later reader failure clears it");
        int stale = generation.begin(); generation.begin();
        check(!generation.publish(stale) && !generation.connected(), "a superseded worker cannot publish");

        // Review case M6: the gen-1 reader fails, but its cleanup is delayed until gen 2 has opened and published a
        // new HID handle. The late cleanup closes only gen 1's handle; gen 2's stays open and connected stays true.
        UsbRecovery.InputGeneration generations = new UsbRecovery.InputGeneration();
        UsbRecovery.ActiveInputs active = new UsbRecovery.ActiveInputs();
        int[] gen1Closes = new int[1], gen2Closes = new int[1];
        int gen1 = generations.begin();
        active.closeAll();
        UsbRecovery.InputHandles gen1Handles = new UsbRecovery.InputHandles();
        active.open(gen1Handles);
        gen1Handles.add(() -> gen1Closes[0]++);
        check(generations.publish(gen1) && generations.connected(), "gen 1 connected");
        check(generations.fail(gen1) && !generations.connected(), "the gen-1 reader fails; its cleanup is queued but delayed");
        // A connect for gen 2 runs before the delayed cleanup: it closes the current set, opens and publishes its own.
        int gen2 = generations.begin();
        active.closeAll();
        check(gen1Closes[0] == 1, "gen 2's connect closed gen 1's handle once");
        UsbRecovery.InputHandles gen2Handles = new UsbRecovery.InputHandles();
        active.open(gen2Handles);
        gen2Handles.add(() -> gen2Closes[0]++);
        check(generations.publish(gen2) && generations.connected(), "gen 2 published its new HID handle");
        // The delayed gen-1 cleanup runs now.
        active.closeFailed(gen1Handles);
        check(gen1Closes[0] == 1, "gen 1's handle is not closed twice");
        check(gen2Closes[0] == 0 && !gen2Handles.closed() && active.isActive(gen2Handles),
                "the late gen-1 cleanup leaves gen 2's handle open and current");
        check(generations.connected() && generations.current(gen2), "connected stays true for gen 2");

        // Without a newer generation, the failed generation's cleanup closes and clears its own set.
        int[] gen3Closes = new int[2];
        int gen3 = generations.begin();
        active.closeAll();
        check(gen2Closes[0] == 1, "a new connect closes the previous generation");
        UsbRecovery.InputHandles gen3Handles = new UsbRecovery.InputHandles();
        active.open(gen3Handles);
        gen3Handles.add(() -> gen3Closes[0]++);
        gen3Handles.add(() -> { throw new IllegalStateException("close failed"); });
        gen3Handles.add(() -> gen3Closes[1]++);
        check(generations.publish(gen3) && generations.fail(gen3), "gen 3 connected, then its reader failed");
        active.closeFailed(gen3Handles);
        check(gen3Closes[0] == 1 && gen3Closes[1] == 1 && !active.isActive(gen3Handles),
                "the failed generation's own handles all close, also past a failing one, and the set is cleared");
        check(!gen3Handles.add(() -> gen3Closes[0]++) && gen3Closes[0] == 2,
                "a handle opened after its generation closed is closed immediately");
        active.closeFailed(gen3Handles); active.closeAll();
        check(gen3Closes[0] == 2 && gen3Closes[1] == 1, "closing again closes nothing twice");

        // Detach: input-only devices keep a separately attached LED board, and the reverse.
        String touchDevice = "/dev/bus/usb/001/002", io4Device = "/dev/bus/usb/001/003", ledBoard = "/dev/bus/usb/001/004";
        Set<String> inputs = Set.of(touchDevice, io4Device);
        Set<String> live = Set.of(touchDevice, io4Device, ledBoard);
        check(UsbRecovery.detachActions(io4Device, inputs, ledBoard, live) == UsbRecovery.DROP_INPUT, "IO4 detach keeps the LED board");
        check(UsbRecovery.detachActions(touchDevice, inputs, ledBoard, live) == UsbRecovery.DROP_INPUT, "touch detach keeps the LED board");
        check(UsbRecovery.detachActions(ledBoard, inputs, ledBoard, live) == UsbRecovery.STOP_LEDS, "LED detach keeps healthy input");
        check(UsbRecovery.detachActions("/dev/bus/usb/001/009", inputs, ledBoard, live) == 0, "an unrelated device changes nothing");
        check(UsbRecovery.detachActions(touchDevice, inputs, touchDevice, live) == (UsbRecovery.DROP_INPUT | UsbRecovery.STOP_LEDS),
                "one board serving both stops both");
        check(UsbRecovery.detachActions(null, inputs, ledBoard, live) == 0, "an unnamed detach with everything attached changes nothing");
        check(UsbRecovery.detachActions(null, inputs, ledBoard, Set.of(touchDevice, io4Device)) == UsbRecovery.STOP_LEDS,
                "an unnamed detach of the LED board stops only the LEDs");
        check(UsbRecovery.detachActions(null, inputs, ledBoard, Set.of()) == (UsbRecovery.DROP_INPUT | UsbRecovery.STOP_LEDS),
                "an unnamed detach of every device stops both");
        check(UsbRecovery.detachActions(ledBoard, Set.of(), null, live) == 0, "nothing running, nothing to stop");

        // Review case M6: two successive hosts (an Activity recreated, or the feature enabled again) never issue the
        // same token, so a late device-less reply to the first host never consumes the second host's request.
        UsbRecovery.PermissionRequests firstHost = new UsbRecovery.PermissionRequests();
        int firstToken = firstHost.asked("/dev/bus/usb/001/002");
        UsbRecovery.PermissionRequests secondHost = new UsbRecovery.PermissionRequests();
        int secondToken = secondHost.asked("/dev/bus/usb/001/002");
        check(firstToken != secondToken && secondToken != UsbRecovery.PermissionRequests.NO_REQUEST,
                "request tokens are process-wide");
        check(secondHost.replied(null, firstToken) == null && secondHost.pending(),
                "the first host's late device-less reply leaves the second host's request pending");
        check("/dev/bus/usb/001/002".equals(secondHost.replied(null, secondToken)),
                "the second host's own reply answers its request");

        // Review case M4: onResume() runs before the window regains focus. Reports arriving in between are discarded,
        // and once both hold, Unity must see a neutral report before it accepts presses again.
        UsbRecovery.Foreground foreground = new UsbRecovery.Foreground();
        UsbBatchQueue reports = new UsbBatchQueue();
        reports.bind(1, 1);
        reports.foreground(foreground.focused(false));
        reports.drain(0, 0);
        reports.foreground(foreground.resumed(true));
        check(!foreground.active(), "a resumed Activity without window focus delivers no input");
        reports.hidReport(1, 0, 1, 1, new byte[] {1, 0}, 2);
        reports.hidReport(1, 0, 1, 2, new byte[] {1, 1}, 2);
        reports.hidReport(1, 0, 1, 3, new byte[] {1, 0}, 2);
        UsbBatchTestSupport.Batch unfocused = UsbBatchTestSupport.decode(reports.drain(4, 0));
        check(unfocused.records.isEmpty() && (unfocused.flags & UsbBatch.FLAG_INPUT_OPEN) == 0,
                "a tap between onResume() and focus is discarded");
        reports.foreground(foreground.focused(true));
        check(foreground.active(), "resumed and focused input flows");
        int focused = UsbBatchTestSupport.decode(reports.drain(5, 0)).flags;
        check((focused & UsbBatch.FLAG_AWAIT_NEUTRAL) != 0 && (focused & UsbBatch.FLAG_RESET) != 0
                && (focused & UsbBatch.FLAG_INPUT_OPEN) != 0, "regaining focus requires a neutral report");
        check(!foreground.focused(false) && !foreground.resumed(false) && !foreground.focused(true),
                "losing either state stops input");
        System.out.println("UsbRecovery: " + checks + " checks passed");
    }
}
