package net.majdata.majdataplay.androidcontroller;

/**
 * The current binding of a USB host together with the keyboard owner that belongs to it, published and retired as one
 * value. No Android dependencies.
 *
 * <p>A binding's keyboard owner is never stored or cleared on its own: it is published with its binding and leaves
 * with it, only through the identity check of {@link #retire(Object)}. A failure of an old binding that resumes after
 * a replacement was published therefore fails that check and cannot clear the replacement's keyboard owner, which
 * would let every controller key pass through to Unity while the replacement reports connected.
 *
 * <p>Changes run under the host's binding lock, which also orders the host's queue updates of the same change; reads
 * see one consistent pair from any thread.
 *
 * @param <B> The binding type.
 * @param <K> The keyboard owner type.
 */
final class UsbBindingSlot<B, K> {
    /** One published binding with its keyboard owner. */
    private static final class Entry<B, K> {
        /** The binding. */
        final B binding;
        /** The binding's keyboard owner, or null when its plan routes no key. */
        final K keyboard;

        /**
         * Creates an entry.
         *
         * @param binding The binding.
         * @param keyboard The binding's keyboard owner, or null.
         */
        Entry(B binding, K keyboard) {
            this.binding = binding;
            this.keyboard = keyboard;
        }
    }

    /** The host's binding lock, held by every change. */
    private final Object lock;
    /** The current entry, or null. */
    private volatile Entry<B, K> current;

    /**
     * Creates an empty slot.
     *
     * @param lock The host's binding lock; every change must hold it.
     */
    UsbBindingSlot(Object lock) {
        this.lock = lock;
    }

    /**
     * Returns the current binding. Any thread.
     *
     * @return The binding, or null.
     */
    B binding() {
        Entry<B, K> entry = current;
        return entry == null ? null : entry.binding;
    }

    /**
     * Returns the keyboard owner of the current binding. Any thread.
     *
     * @return The owner, or null without a binding or when its plan routes no key.
     */
    K keyboard() {
        Entry<B, K> entry = current;
        return entry == null ? null : entry.keyboard;
    }

    /**
     * Publishes a binding with its keyboard owner, replacing the current one. The caller holds the binding lock.
     *
     * @param binding The binding.
     * @param keyboard The binding's keyboard owner, or null when its plan routes no key.
     * @throws IllegalStateException The caller does not hold the binding lock.
     */
    void publish(B binding, K keyboard) {
        requireLock();
        current = new Entry<>(binding, keyboard);
    }

    /**
     * Retires a binding with its keyboard owner when it is still the current one. The caller holds the binding lock.
     *
     * @param expected The binding to retire.
     * @return True when it was current and is retired; false when another binding, or none, is current, which then
     *         stays unchanged.
     * @throws IllegalStateException The caller does not hold the binding lock.
     */
    boolean retire(B expected) {
        requireLock();
        Entry<B, K> entry = current;
        if (entry == null || entry.binding != expected) {
            return false;
        }
        current = null;
        return true;
    }

    /**
     * Throws when the calling thread does not hold the binding lock.
     *
     * @throws IllegalStateException The lock is not held.
     */
    private void requireLock() {
        if (!Thread.holdsLock(lock)) {
            throw new IllegalStateException("the binding lock is not held");
        }
    }
}
