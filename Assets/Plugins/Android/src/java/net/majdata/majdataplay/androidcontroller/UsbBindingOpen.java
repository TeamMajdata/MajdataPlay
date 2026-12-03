package net.majdata.majdataplay.androidcontroller;

/**
 * The ordered open of one binding under the process-wide {@link UsbDeviceOwnership}. The binding claims its device
 * first; while another binding of any host still owns it, the claim is parked without blocking a thread and this open
 * runs again once that binding released the device. A paused host never opens: an open that is due while the host is
 * paused, also one resumed by a release, is deferred without claiming the device and runs again on {@link #resume()}.
 * The host's open steps run only while the binding owns the device; any exception they throw ends the binding through
 * the host's failure path at once, so its device is released, a parked replacement resumes, and the host never stays
 * connecting. The recheck of the plan blocks while it reads the descriptor, so the pause is checked again after it,
 * before any channel opens or writes its startup bytes: a host paused meanwhile releases the device, opens nothing and
 * runs the whole open once more on its resume. No Android dependency.
 */
final class UsbBindingOpen {
    /** The host operations the open needs. */
    interface Host {
        /**
         * Returns whether the binding is still the host's current binding and the host was not destroyed.
         *
         * @return True while the binding may open.
         */
        boolean current();

        /**
         * Returns whether the host is resumed, so channels may open and write.
         *
         * @return True while resumed.
         */
        boolean resumed();

        /**
         * Runs a task later on the host's I/O thread.
         *
         * @param task The task.
         */
        void later(Runnable task);

        /**
         * Rechecks the plan against the device's current descriptor; blocks while it reads the descriptor. Reports its
         * own rejection. Runs while the binding owns its device; opens no channel.
         *
         * @return True when the plan still fits the device; false when it was rejected and the binding ended.
         * @throws RuntimeException Any failure, such as a failed permission query; the open ends the binding then.
         */
        boolean revalidate();

        /**
         * Opens the binding's channels and writes their startup bytes; reports its own failures. Runs while the binding
         * owns its device and the host is resumed, right after {@link #revalidate()} accepted the plan.
         *
         * @throws RuntimeException Any failure; the open ends the binding then.
         */
        void open();

        /**
         * Ends the binding after a failure: leaves the connecting state, closes what opened and releases the device.
         *
         * @param message A diagnostic message.
         */
        void fail(String message);
    }

    /** The process-wide device ownership. */
    private final UsbDeviceOwnership ownership;
    /** The device path. */
    private final String device;
    /** The owner that claims the device, the binding. */
    private final Object owner;
    /** The host. */
    private final Host host;
    /** Whether an open was deferred while the host was paused; guarded by this. */
    private boolean deferred;

    /**
     * Creates the open of a binding.
     *
     * @param ownership The process-wide device ownership.
     * @param device The device path.
     * @param owner The owner that claims the device, the binding.
     * @param host The host.
     */
    UsbBindingOpen(UsbDeviceOwnership ownership, String device, Object owner, Host host) {
        this.ownership = ownership;
        this.device = device;
        this.owner = owner;
        this.host = host;
    }

    /**
     * Claims the device and opens the binding. Parks the claim while another binding owns the device, defers the open
     * while the host is paused, and turns any exception of the open steps into a failure of the binding. I/O thread.
     */
    void start() {
        if (!host.current() || defer()) {
            return;
        }
        if (!ownership.claim(device, owner, () -> host.later(this::start))) {
            return;
        }
        if (!host.current() || defer()) {
            // Nothing of the binding opened; the device is free again at once.
            ownership.release(device, owner);
            return;
        }
        try {
            if (!host.revalidate()) {
                return;
            }
            if (!host.current() || defer()) {
                // Paused or replaced while the recheck blocked: nothing of the binding opened, so the device is free
                // again at once, and a deferred open rechecks the plan again on the resume.
                ownership.release(device, owner);
                return;
            }
            host.open();
        }
        catch (RuntimeException error) {
            // The failure path releases the device after closing what opened, so a parked replacement resumes.
            host.fail("the open failed: " + error);
        }
    }

    /** Runs a deferred open again once the host resumed. Call after the host's resumed state became true. */
    synchronized void resume() {
        if (deferred) {
            deferred = false;
            host.later(this::start);
        }
    }

    /**
     * Returns whether an open waits for the host's resume.
     *
     * @return True while deferred.
     */
    synchronized boolean deferred() {
        return deferred;
    }

    /**
     * Defers the open while the host is paused. Shares the lock with {@link #resume()}, so a resume that follows the
     * check always finds the deferral.
     *
     * @return True when the host is paused and the open was deferred.
     */
    private synchronized boolean defer() {
        if (host.resumed()) {
            return false;
        }
        deferred = true;
        return true;
    }
}
