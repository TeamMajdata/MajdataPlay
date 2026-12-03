package net.majdata.majdataplay.androidcontroller;

import java.lang.reflect.Field;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;

/**
 * Splits the Unity player's public {@code displayChanged(0, surface)} into its two parts, so an external surface can
 * be submitted while the phone view stays attached and the phone view removed only later, see
 * {@link ExternalHandoff}. No Android dependency, so the rules can be tested without a device. UI thread only.
 *
 * <p>For a non-null surface, {@code displayChanged} sets the player's private {@value #OVERRIDE} flag and removes the
 * player's phone root view in the same UI turn, before it queues the new target through the private
 * {@value #UPDATE}. The phone {@code SurfaceView} then disconnects its producer while Unity's graphics worker may still
 * render the last phone frame. This adapter calls {@value #UPDATE} alone ({@link #submit}) and performs the flag and
 * view change once the target was confirmed ({@link #commit}).
 *
 * <p>Both members are resolved once per player class. A Unity version without them is reported through
 * {@link #available()}, so the caller can keep the game on the phone instead of using the unsafe public path.
 */
final class PlayerDisplayAccess {
    /** The private method of {@code UnityPlayerForActivityOrService} that queues a surface change for one window. */
    static final String UPDATE = "updateDisplayInternal";
    /** The private field of {@code UnityPlayerForActivityOrService} that keeps Unity off its phone surface. */
    static final String OVERRIDE = "mMainDisplayOverride";
    /** The window index of Unity's primary display. */
    static final int PRIMARY_WINDOW = 0;

    /** The owning player's phone root view and the frame layout it belongs to. */
    interface PhoneRoot {
        /**
         * Returns the player's frame layout.
         *
         * @return The frame layout, or null when the player has none yet.
         */
        Object frame();

        /**
         * Returns the current parent of the player's phone root view.
         *
         * @return The parent, or null while the view is not attached.
         */
        Object parent();

        /** Removes the phone root view from the frame layout. */
        void detach();
    }

    /** The resolved surface method, or null when the player class has no usable one. */
    private final Method update;
    /** The resolved override field, or null when the player class has no usable one. */
    private final Field override;
    /** Why the members are unavailable, or null when they are available. */
    private final String unavailable;

    /**
     * Resolves the members on a player class.
     *
     * @param playerClass The Unity player class, or null when it could not be loaded.
     * @param surfaceClass The surface parameter type of {@value #UPDATE}.
     */
    PlayerDisplayAccess(Class<?> playerClass, Class<?> surfaceClass) {
        Method method = null;
        Field field = null;
        String reason = null;
        if (playerClass == null || surfaceClass == null) {
            reason = "the Unity player class is unavailable";
        }
        else {
            try {
                method = playerClass.getDeclaredMethod(UPDATE, int.class, surfaceClass);
                field = playerClass.getDeclaredField(OVERRIDE);
                if (method.getReturnType() != boolean.class || Modifier.isStatic(method.getModifiers())) {
                    reason = playerClass.getName() + "." + UPDATE + " has an unexpected signature";
                }
                else if (field.getType() != boolean.class || Modifier.isStatic(field.getModifiers())
                    || Modifier.isFinal(field.getModifiers())) {
                    reason = playerClass.getName() + "." + OVERRIDE + " has an unexpected type";
                }
                else {
                    method.setAccessible(true);
                    field.setAccessible(true);
                }
            }
            catch (NoSuchMethodException | NoSuchFieldException | SecurityException | LinkageError error) {
                reason = playerClass.getName() + " display members are unavailable: " + error.getClass().getSimpleName();
            }
            catch (RuntimeException error) {
                // InaccessibleObjectException on a future runtime, without a compile-time dependency on it.
                reason = playerClass.getName() + " display members are inaccessible: " + error.getClass().getSimpleName();
            }
        }
        update = reason == null ? method : null;
        override = reason == null ? field : null;
        unavailable = reason;
    }

    /**
     * Returns whether the two-part surface change is available.
     *
     * @return True when both members were resolved.
     */
    boolean available() {
        return unavailable == null;
    }

    /**
     * Returns why the two-part surface change is unavailable.
     *
     * @return The reason, or null when {@link #available()} is true.
     */
    String unavailableReason() {
        return unavailable;
    }

    /**
     * Queues a new target for Unity's primary window without touching the override flag or any view.
     *
     * @param player The owning Activity's player.
     * @param surface The new target, or null to detach the primary window.
     * @return True when the player queued the change; false while its native player is not initialized yet.
     * @throws IllegalStateException The members are unavailable, {@code player} is no Unity player, or the call
     *                               failed.
     */
    boolean submit(Object player, Object surface) {
        requirePlayer(player);
        try {
            return (Boolean) update.invoke(player, PRIMARY_WINDOW, surface);
        }
        catch (InvocationTargetException error) {
            Throwable cause = error.getCause() == null ? error : error.getCause();
            throw new IllegalStateException(UPDATE + " threw " + cause.getClass().getSimpleName(), cause);
        }
        catch (IllegalAccessException | RuntimeException error) {
            throw new IllegalStateException(UPDATE + " failed: " + error.getClass().getSimpleName(), error);
        }
    }

    /**
     * Returns the player's override flag.
     *
     * @param player The owning Activity's player.
     * @return True while Unity ignores its phone surface callbacks.
     * @throws IllegalStateException The members are unavailable, {@code player} is no Unity player, or the read
     *                               failed.
     */
    boolean overridden(Object player) {
        requirePlayer(player);
        try {
            return override.getBoolean(player);
        }
        catch (IllegalAccessException | RuntimeException error) {
            throw new IllegalStateException(OVERRIDE + " unreadable: " + error.getClass().getSimpleName(), error);
        }
    }

    /**
     * Commits a submitted external target: sets the override flag first, so the phone view's coming surface
     * destruction no longer detaches Unity's primary window, then removes the phone root view when it is attached to
     * the player's frame layout. A view that was never attached, for example on a cold start, is left alone. A failed
     * removal clears the flag again.
     *
     * @param player The owning Activity's player.
     * @param root The player's phone root view.
     * @return Null when the target was committed, otherwise why nothing was changed.
     */
    String commit(Object player, PhoneRoot root) {
        if (!available()) {
            return unavailable;
        }
        if (player == null || !update.getDeclaringClass().isInstance(player)) {
            return "no Unity player owns the route";
        }
        Object frame = root.frame();
        Object parent = root.parent();
        if (frame == null) {
            return "the player has no frame layout";
        }
        if (parent != null && parent != frame) {
            return "the phone view belongs to another parent";
        }
        try {
            override.setBoolean(player, true);
        }
        catch (IllegalAccessException | RuntimeException error) {
            return OVERRIDE + " not set: " + error.getClass().getSimpleName();
        }
        if (parent == null) {
            return null;
        }
        try {
            root.detach();
            return null;
        }
        catch (RuntimeException error) {
            try {
                override.setBoolean(player, false);
            }
            catch (IllegalAccessException | RuntimeException ignored) {
                // The flag stays set; the caller's rollback rebinds the still-attached phone holder explicitly.
            }
            return "the phone view was not removed: " + error.getClass().getSimpleName();
        }
    }

    /**
     * Checks that the members are available and that an object is a Unity player.
     *
     * @param player The object to check.
     * @throws IllegalStateException The members are unavailable or {@code player} is no Unity player.
     */
    private void requirePlayer(Object player) {
        if (!available()) {
            throw new IllegalStateException(unavailable);
        }
        if (player == null || !update.getDeclaringClass().isInstance(player)) {
            throw new IllegalStateException("no Unity player owns the route");
        }
    }
}
