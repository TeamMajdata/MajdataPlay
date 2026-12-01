package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collection;
import java.util.HashSet;
import java.util.List;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;

/** USB recovery decisions of the controller, kept free of Android dependencies for tests. */
final class UsbRecovery {
    /** The first delay before reopening an input transport that failed while its device stayed attached. */
    static final long FIRST_RETRY_MS = 1000;
    /** The longest delay between input reopen attempts. */
    static final long MAX_RETRY_MS = 30000;
    private UsbRecovery() {}

    /**
     * Returns whether a detach broadcast concerns a device bound to an active channel. A broadcast without a device
     * is reconciled against the devices that are still attached instead of stopping everything.
     * @param detached The detached device name, or null when the broadcast did not name one.
     * @param bound The device names currently opened by input or lighting.
     * @param attached The device names still attached, read after the broadcast.
     */
    static boolean affects(String detached, Collection<String> bound, Collection<String> attached) {
        if (detached != null) return bound.contains(detached);
        for (String device : bound) if (!attached.contains(device)) return true;
        return false;
    }

    /** Detach action: close the touch and IO4 input transports. */
    static final int DROP_INPUT = 1;
    /** Detach action: stop the LED worker. */
    static final int STOP_LEDS = 2;

    /**
     * Plans the reaction to a detach broadcast. Input and lighting may live on separate devices: losing one keeps the
     * other running. Unrelated devices change nothing, and an unnamed detach stops only what is no longer attached.
     * @param detached The detached device name, or null when the broadcast did not name one.
     * @param inputDevices The device names opened by the input transports.
     * @param ledDevice The device name the lighting runs on, or null.
     * @param attached The device names still attached, read after the broadcast.
     * @return A combination of {@link #DROP_INPUT} and {@link #STOP_LEDS}.
     */
    static int detachActions(String detached, Collection<String> inputDevices, String ledDevice,
                             Collection<String> attached) {
        int actions = 0;
        if (affects(detached, inputDevices, attached)) actions |= DROP_INPUT;
        if (ledDevice != null && affects(detached, java.util.Collections.singleton(ledDevice), attached)) actions |= STOP_LEDS;
        return actions;
    }

    /**
     * USB permission bookkeeping per attached device. Android is asked at most once per attachment; a denial waits
     * for a new attachment or for the feature to be enabled again. Detaching an unrelated device keeps every entry.
     */
    static final class PermissionRequests {
        /** The token of a reply that belongs to no request. */
        static final int NO_REQUEST = 0;
        /**
         * The source of request tokens. It is process-wide, so a host that replaced an earlier one never reuses a token
         * that a late reply to the earlier host may still carry.
         */
        private static final AtomicInteger NEXT_REQUEST_TOKEN = new AtomicInteger(NO_REQUEST);

        private final Set<String> asked = new HashSet<>();
        private String pending;
        /** The token of the outstanding request, or {@link #NO_REQUEST}. */
        private int pendingToken = NO_REQUEST;

        /** Returns whether the permission of {@code device} may be requested now. */
        synchronized boolean mayAsk(String device) { return pending == null && !asked.contains(device); }

        /**
         * Records a request for {@code device}; its reply is outstanding until {@link #replied}.
         *
         * @param device The device the permission is requested for.
         * @return The token the reply must carry; never {@link #NO_REQUEST}.
         */
        synchronized int asked(String device) {
            asked.add(device);
            pending = device;
            int token = NEXT_REQUEST_TOKEN.incrementAndGet();
            if (token == NO_REQUEST) {
                token = NEXT_REQUEST_TOKEN.incrementAndGet();
            }
            pendingToken = token;
            return pendingToken;
        }

        /**
         * Records a permission reply. Only the reply to the outstanding request ends it: a reply carrying another
         * token belongs to an earlier attachment or request and changes nothing, even when it names no device. A
         * denied device is not asked again during this attachment.
         *
         * @param device The device the reply names, or null when it names none.
         * @param token The token the reply carries, or {@link #NO_REQUEST} when it carries none.
         * @return The device the reply answered, or null when it is stale.
         */
        synchronized String replied(String device, int token) {
            if (pending == null || token != pendingToken) {
                return null;
            }
            if (device != null && !device.equals(pending)) {
                return null;
            }
            String answered = pending;
            clearPending();
            return answered;
        }

        /** Returns whether a request is outstanding. */
        synchronized boolean pending() { return pending != null; }

        /** Returns the device whose permission reply is outstanding, or null. */
        synchronized String pendingDevice() { return pending; }

        /**
         * Forgets the devices that were detached: the named one, or for an unnamed broadcast every device that is no
         * longer attached. Entries of devices that stay attached are kept.
         */
        synchronized void detached(String detached, Collection<String> attached) {
            if (detached != null) {
                asked.remove(detached);
                if (detached.equals(pending)) {
                    clearPending();
                }
                return;
            }
            asked.retainAll(attached);
            if (pending != null && !attached.contains(pending)) {
                clearPending();
            }
        }

        /** Forgets everything, when the feature is enabled again. */
        synchronized void reset() {
            asked.clear();
            clearPending();
        }

        /** Ends the outstanding request without a reply; its late reply is then stale. */
        private void clearPending() {
            pending = null;
            pendingToken = NO_REQUEST;
        }
    }

    /**
     * Chooses the device whose USB permission to request among the supported candidates that lack it. A device the
     * user denied during its attachment is skipped, so another supported device can still be asked.
     *
     * @param candidates The device names that need the permission, in preference order.
     * @param denied The device names the user denied during their attachment.
     * @return The first candidate that was not denied, or null when there is none.
     */
    static String permissionCandidate(List<String> candidates, Collection<String> denied) {
        for (String candidate : candidates) {
            if (!denied.contains(candidate)) {
                return candidate;
            }
        }
        return null;
    }

    /**
     * Returns the devices a controller may be selected from: every candidate except those the user denied during
     * their attachment. A denied device is skipped before selection, so it never hides an already granted or another
     * supported device.
     *
     * @param descriptors The prefiltered candidates.
     * @param denied The device names the user denied during their attachment.
     * @return The candidates that were not denied, in their original order.
     */
    static List<UsbDeviceDescriptor> selectable(List<UsbDeviceDescriptor> descriptors, Collection<String> denied) {
        List<UsbDeviceDescriptor> selectable = new ArrayList<>(descriptors.size());
        for (UsbDeviceDescriptor descriptor : descriptors) {
            if (!denied.contains(descriptor.deviceName)) {
                selectable.add(descriptor);
            }
        }
        return selectable;
    }

    /**
     * Whether controller input reaches the game. Input flows only while the Activity is resumed and its window has
     * focus: {@code onResume()} runs before the window regains focus, and reports arriving in between are discarded.
     * UI thread.
     */
    static final class Foreground {
        /** Whether the Activity is resumed. */
        private boolean resumed;
        /** Whether the Activity window has focus. */
        private boolean focused;

        /**
         * Applies the Activity's resumed state.
         *
         * @param value Whether the Activity is resumed.
         * @return Whether input flows now.
         */
        boolean resumed(boolean value) {
            resumed = value;
            return active();
        }

        /**
         * Applies the window focus.
         *
         * @param value Whether the Activity window has focus.
         * @return Whether input flows now.
         */
        boolean focused(boolean value) {
            focused = value;
            return active();
        }

        /**
         * Returns whether input flows.
         *
         * @return True while the Activity is resumed and its window has focus.
         */
        boolean active() {
            return resumed && focused;
        }
    }

    /**
     * The input connection generation and its connected flag, changed only together under one lock. A reader that
     * fails for generation {@code G} ends {@code G} atomically, so a worker that finishes opening {@code G} afterwards
     * can no longer publish it as connected and the scheduled retry reopens the transports.
     */
    static final class InputGeneration {
        private int generation;
        private boolean connected;

        /** Starts a new generation for a connect, disconnect or detach; the previous one is no longer connected. */
        synchronized int begin() { connected = false; return ++generation; }

        /**
         * Publishes {@code gen} as connected unless it ended meanwhile.
         * @return True when {@code gen} is current and now connected.
         */
        synchronized boolean publish(int gen) {
            if (gen != generation) return false;
            connected = true;
            return true;
        }

        /**
         * Ends {@code gen} after one of its readers failed.
         * @return True for the first failure of the current generation; false when it already ended.
         */
        synchronized boolean fail(int gen) {
            if (gen != generation) return false;
            generation++;
            connected = false;
            return true;
        }

        /** Returns whether {@code gen} is still the current generation. */
        synchronized boolean current(int gen) { return gen == generation; }
        /** Returns the current generation. */
        synchronized int get() { return generation; }
        /** Returns whether the current generation finished opening its transports. */
        synchronized boolean connected() { return connected; }
    }

    /**
     * The transports one input connection generation opened, closed together and at most once. A reader that fails
     * closes the set of its own generation only, so its late cleanup can never close a newer generation's transports.
     */
    static final class InputHandles {
        private final ArrayList<Runnable> closers = new ArrayList<>();
        private boolean closed;

        /**
         * Registers the close action of a transport this generation opened.
         * @param closer Closes the transport; it runs once, on the thread that closes the set.
         * @return True when registered; false when the set was already closed and {@code closer} ran immediately.
         */
        boolean add(Runnable closer) {
            synchronized (this) {
                if (!closed) { closers.add(closer); return true; }
            }
            closer.run();
            return false;
        }

        /** Returns whether the set was closed. */
        synchronized boolean closed() { return closed; }

        /** Closes every registered transport once, newest first. A failing close never keeps the others open. */
        void close() {
            ArrayList<Runnable> due;
            synchronized (this) {
                if (closed) return;
                closed = true;
                due = new ArrayList<>(closers);
                closers.clear();
            }
            for (int i = due.size() - 1; i >= 0; i--) {
                try { due.get(i).run(); }
                catch (RuntimeException ignored) {}
            }
        }
    }

    /** The input transport set the controller currently uses; connect, disconnect and detach replace or close it. */
    static final class ActiveInputs {
        private InputHandles active;

        /**
         * Makes {@code handles} the current set and closes the set it replaces.
         * @param handles The set of the generation that opens its transports now.
         */
        void open(InputHandles handles) {
            InputHandles previous;
            synchronized (this) { previous = active; active = handles; }
            if (previous != null && previous != handles) previous.close();
        }

        /** Closes and clears the current set, for a new connection, a disconnect or the controller's detach. */
        void closeAll() {
            InputHandles previous;
            synchronized (this) { previous = active; active = null; }
            if (previous != null) previous.close();
        }

        /**
         * Closes the set of a failed generation. The current set is cleared only when it is that set: a newer
         * generation that already published its transports keeps them open.
         * @param failed The set of the generation whose reader failed.
         */
        void closeFailed(InputHandles failed) {
            synchronized (this) { if (active == failed) active = null; }
            failed.close();
        }

        /** Returns whether {@code handles} is the current set. */
        synchronized boolean isActive(InputHandles handles) { return active == handles; }
    }

    /**
     * Backoff for reopening a failed input transport. Each scheduled retry belongs to the connection
     * generation it was scheduled for; any later connect, disconnect or detach invalidates it.
     */
    static final class InputRetry {
        private int failures;

        /** Records one more failure and returns the delay before the next attempt. */
        long failed() {
            failures++;
            return Math.min(MAX_RETRY_MS, FIRST_RETRY_MS << Math.min(failures - 1, 5));
        }

        /** Forgets earlier failures after inputs connected successfully. */
        void reset() { failures = 0; }

        /**
         * Returns whether a retry may still run.
         * @param scheduled The generation the retry was scheduled for.
         * @param current The current connection generation.
         * @param available Whether the feature is enabled, the Activity is resumed and the device is still attached.
         */
        static boolean due(int scheduled, int current, boolean available) {
            return scheduled == current && available;
        }
    }
}
