package net.majdata.majdataplay.androidcontroller;

import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.lang.reflect.Modifier;

/**
 * Removes the preserved-content picture that the owning Unity player keeps above its phone {@code SurfaceView} once
 * the game returns from an external surface. No Android dependency, so the rules can be tested without a device. UI
 * thread only.
 *
 * <p>When its phone surface is destroyed, the Unity player copies the last phone frame into a full-screen view and
 * shows it above the new phone surface when that surface is created again; only an Activity resume or the player's
 * package-private {@value #METHOD} removes it. A route that hands the phone surface back through
 * {@code displayChanged(0, null)} never resumes the Activity, so without this the phone kept showing the old picture
 * while the game rendered underneath. The method takes no argument, returns nothing and posts the removal of exactly
 * that player's view to the UI thread; it is idempotent, so a picture a real resume already removed is no error.
 *
 * <p>The method is resolved once per player class. A Unity version without it is reported through
 * {@link #available()}, so the caller can keep the game on the phone instead of routing it to an external surface it
 * could not return from cleanly.
 */
final class PhoneContentReveal {
    /** The package-private method of {@code UnityPlayerForActivityOrService} that removes the preserved content. */
    static final String METHOD = "hidePreservedContent";

    /** The resolved method, or null when the player class has no usable one. */
    private final Method method;
    /** Why the method is unavailable, or null when it is available. */
    private final String unavailable;

    /**
     * Resolves the method on a player class.
     *
     * @param playerClass The Unity player class, or null when it could not be loaded.
     */
    PhoneContentReveal(Class<?> playerClass) {
        Method found = null;
        String reason = null;
        if (playerClass == null) {
            reason = "the Unity player class is unavailable";
        }
        else {
            try {
                found = playerClass.getDeclaredMethod(METHOD);
                if (found.getReturnType() != void.class || Modifier.isStatic(found.getModifiers())) {
                    reason = playerClass.getName() + "." + METHOD + " has an unexpected signature";
                    found = null;
                }
                else {
                    found.setAccessible(true);
                }
            }
            catch (NoSuchMethodException | SecurityException | LinkageError error) {
                reason = playerClass.getName() + "." + METHOD + " is unavailable: " + error.getClass().getSimpleName();
                found = null;
            }
            catch (RuntimeException error) {
                // InaccessibleObjectException on a future runtime, without a compile-time dependency on it.
                reason = playerClass.getName() + "." + METHOD + " is inaccessible: " + error.getClass().getSimpleName();
                found = null;
            }
        }
        method = found;
        unavailable = reason;
    }

    /**
     * Returns whether the preserved content can be removed.
     *
     * @return True when the method was resolved.
     */
    boolean available() {
        return method != null;
    }

    /**
     * Returns why the preserved content cannot be removed.
     *
     * @return The reason, or null when {@link #available()} is true.
     */
    String unavailableReason() {
        return unavailable;
    }

    /**
     * Removes the preserved content of one player.
     *
     * @param player The owning Activity's player.
     * @return Null when the player accepted the removal, otherwise why it failed.
     */
    String reveal(Object player) {
        if (method == null) {
            return unavailable;
        }
        if (player == null || !method.getDeclaringClass().isInstance(player)) {
            return "no Unity player owns the phone surface";
        }
        try {
            method.invoke(player);
            return null;
        }
        catch (InvocationTargetException error) {
            Throwable cause = error.getCause() == null ? error : error.getCause();
            return METHOD + " threw " + cause.getClass().getSimpleName();
        }
        catch (IllegalAccessException | RuntimeException error) {
            return METHOD + " failed: " + error.getClass().getSimpleName();
        }
    }
}
