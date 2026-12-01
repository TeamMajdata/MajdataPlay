package net.majdata.majdataplay.androidcontroller;

import java.util.HashSet;
import java.util.Set;

/**
 * Routes the keys of the bound controller keyboard synchronously from {@code Activity.dispatchKeyEvent}, before it
 * returns. Unity's open plan supplies the routed key codes and their managed button slots; a plan without a keyboard
 * installs no route, so the keyboard keeps working as an ordinary Android keyboard. A key keeps its owner from press
 * to release, so neither the game nor a text field ever sees half of a key. No Android dependency.
 */
final class KeyboardState {
    /** The routed Android key codes. */
    private final int[] codes;
    /** The managed button slot of each routed key code. */
    private final int[] slots;
    /** The keys pressed into the game, by device and key code. */
    private final Set<Long> held = new HashSet<>();
    /** Keys whose press went to Unity; their repeats and release follow it there. */
    private final Set<Long> passed = new HashSet<>();
    /** Game-held keys released for the game while a Unity text field has focus, until their release. */
    private final Set<Long> muted = new HashSet<>();

    /**
     * Creates a router.
     *
     * @param codes The routed Android key codes.
     * @param slots The managed button slot of each key code, 0 to 31.
     * @throws IllegalArgumentException The arrays differ in length or a slot is out of range.
     */
    KeyboardState(int[] codes, int[] slots) {
        if (codes.length != slots.length) {
            throw new IllegalArgumentException("Every routed key needs a slot");
        }
        for (int slot : slots) {
            if (slot < 0 || slot > 31) {
                throw new IllegalArgumentException("A button slot must be 0 to 31");
            }
        }
        this.codes = codes.clone();
        this.slots = slots.clone();
    }

    /**
     * Returns the key of a device and key code.
     *
     * @param device The input device ID.
     * @param code The Android key code.
     * @return The combined key.
     */
    private static long key(int device, int code) {
        return ((long) device << 32) | (code & 0xffffffffL);
    }

    /**
     * Returns the managed button slot of a key code.
     *
     * @param code The Android key code.
     * @return The slot, or -1 when the key is not routed.
     */
    int slot(int code) {
        for (int i = 0; i < codes.length; i++) {
            if (codes[i] == code) {
                return slots[i];
            }
        }
        return -1;
    }

    /**
     * Returns whether a key code is routed to a button.
     *
     * @param code The Android key code.
     * @return True for a routed key.
     */
    boolean mapped(int code) {
        return slot(code) >= 0;
    }

    /**
     * Routes a key of the bound controller keyboard and updates the held state. Only enabled, routed keys become game
     * presses, and never while a Unity text field has focus. A press keeps its owner until release.
     *
     * @param device The input device ID.
     * @param code The Android key code.
     * @param down Whether this is a key-down.
     * @param repeat The repeat count of a key-down.
     * @param inputEnabled Whether game input accepts presses.
     * @param textFocused Whether a Unity text field has focus.
     * @return True when the game consumes the event; false passes it to Unity.
     */
    boolean route(int device, int code, boolean down, int repeat, boolean inputEnabled, boolean textFocused) {
        long key = key(device, code);
        if (!down) {
            muted.remove(key);
            if (held.remove(key)) {
                return true;
            }
            passed.remove(key);
            return false;
        }
        if (held.contains(key)) {
            return true;
        }
        if (passed.contains(key)) {
            return false;
        }
        if (inputEnabled && !textFocused && mapped(code)) {
            // A repeat without its press (after focus loss) is swallowed but does not rearm the button.
            if (repeat == 0) {
                held.add(key);
            }
            return true;
        }
        passed.add(key);
        return false;
    }

    /** Releases held game keys for the game while a text field takes focus; their key-ups stay consumed. */
    void muteHeld() {
        muted.addAll(held);
    }

    /**
     * Returns the held buttons the game sees.
     *
     * @return The button bits by managed slot; muted keys are excluded.
     */
    int mask() {
        int result = 0;
        for (long key : held) {
            if (muted.contains(key)) {
                continue;
            }
            int slot = slot((int) key);
            if (slot >= 0) {
                result |= 1 << slot;
            }
        }
        return result;
    }

    /** Forgets every key, after focus loss or a binding change. */
    void clear() {
        held.clear();
        passed.clear();
        muted.clear();
    }
}
