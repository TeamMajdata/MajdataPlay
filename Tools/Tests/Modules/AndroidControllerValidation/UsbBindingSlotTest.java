package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;

/**
 * Checks that a USB host's keyboard owner is published and retired only together with its binding: a failure of an
 * old binding that pauses after retiring it, while the UI thread connects a replacement, never clears the
 * replacement's keyboard owner when it resumes, so the replacement's controller keys keep becoming game buttons.
 */
public final class UsbBindingSlotTest {
    /** The number of passed checks. */
    private static int checks;
    /** The vendor ID of the controller. */
    private static final int VENDOR = 0x0CA3;
    /** The product ID of the controller. */
    private static final int PRODUCT = 0x0021;
    /** The Android key code routed to button slot 0. */
    private static final int KEY_A1 = 51;
    /** The USB device path of the controller. */
    private static final String PATH = "/dev/bus/usb/001/004";

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /**
     * Creates the keyboard owner of one binding, as {@code UsbControllerHost.connect} does.
     *
     * @param buttons Receives the button changes: the slot when pressed, its complement when released.
     * @return The owner.
     */
    private static UsbKeyboardOwnership<int[]> owner(List<Integer> buttons) {
        Map<String, int[]> attached = Map.of(PATH, new int[]{VENDOR, PRODUCT});
        return new UsbKeyboardOwnership<>(PATH, new KeyboardState(new int[]{KEY_A1}, new int[]{0}), () -> attached,
            device -> device[0], device -> device[1], (slot, down) -> buttons.add(down ? slot : ~slot));
    }

    /**
     * Routes a controller key press the way {@code UsbControllerHost.handleKey} does.
     *
     * @param slot The host's binding slot.
     * @return True when the key became a game button.
     */
    private static boolean press(UsbBindingSlot<String, UsbKeyboardOwnership<int[]>> slot) {
        UsbKeyboardOwnership<int[]> owner = slot.keyboard();
        return owner != null && owner.route(VENDOR, PRODUCT, true, false, 7, KEY_A1, true, 0, false);
    }

    /**
     * Waits for a latch.
     *
     * @param latch The latch.
     */
    private static void await(CountDownLatch latch) {
        try {
            check(latch.await(5, TimeUnit.SECONDS), "the other thread arrived in time");
        }
        catch (InterruptedException error) {
            throw new AssertionError(error);
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     * @throws InterruptedException The test thread was interrupted.
     */
    public static void main(String[] args) throws InterruptedException {
        Object lock = new Object();
        UsbBindingSlot<String, UsbKeyboardOwnership<int[]>> slot = new UsbBindingSlot<>(lock);
        List<Integer> oldButtons = new ArrayList<>();
        List<Integer> newButtons = new ArrayList<>();
        UsbKeyboardOwnership<int[]> oldOwner = owner(oldButtons);
        UsbKeyboardOwnership<int[]> newOwner = owner(newButtons);
        String old = "generation 1";
        String replacement = "generation 2";
        check(slot.binding() == null && slot.keyboard() == null && !press(slot), "an empty slot routes no key");
        synchronized (lock) {
            slot.publish(old, oldOwner);
        }
        check(slot.binding() == old && slot.keyboard() == oldOwner, "a binding is published with its keyboard owner");

        // Review case M2: the old binding's I/O thread fails, retires its binding under the binding lock and pauses.
        CountDownLatch retired = new CountDownLatch(1);
        CountDownLatch resume = new CountDownLatch(1);
        boolean[] firstRetire = {false};
        boolean[] lateRetire = {true};
        Thread io = new Thread(() -> {
            synchronized (lock) {
                firstRetire[0] = slot.retire(old);
            }
            retired.countDown();
            await(resume);
            // The resumed failure path, or a second failure report of the same binding, checks the identity again.
            synchronized (lock) {
                lateRetire[0] = slot.retire(old);
            }
        }, "old binding I/O");
        io.setDaemon(true);
        io.start();
        await(retired);
        check(firstRetire[0] && slot.binding() == null && slot.keyboard() == null && !press(slot),
            "the old failure retires its binding together with its keyboard owner");
        // A queued UI selection sees no binding and connects the replacement before the old failure resumes.
        synchronized (lock) {
            slot.publish(replacement, newOwner);
        }
        resume.countDown();
        io.join(5000);
        check(!io.isAlive() && !lateRetire[0], "the resumed old failure fails the identity check");
        check(slot.binding() == replacement && slot.keyboard() == newOwner,
            "the replacement keeps its binding and its keyboard owner");
        check(press(slot) && newButtons.equals(List.of(0)) && oldButtons.isEmpty(),
            "a controller key still becomes the replacement's button instead of passing through");

        synchronized (lock) {
            check(!slot.retire(null) && !slot.retire("generation 3") && slot.keyboard() == newOwner,
                "retiring another binding changes nothing");
            check(slot.retire(replacement) && slot.binding() == null && slot.keyboard() == null,
                "the replacement leaves with its keyboard owner");
            slot.publish(old, null);
        }
        check(slot.binding() == old && slot.keyboard() == null && !press(slot),
            "a binding whose plan routes no key has no keyboard owner");

        boolean publishThrew = false;
        try {
            slot.publish(replacement, newOwner);
        }
        catch (IllegalStateException expected) {
            publishThrew = true;
        }
        boolean retireThrew = false;
        try {
            slot.retire(old);
        }
        catch (IllegalStateException expected) {
            retireThrew = true;
        }
        check(publishThrew && retireThrew && slot.binding() == old, "a change without the binding lock is rejected");
        System.out.println("PASS: " + checks + " USB binding slot checks");
    }
}
