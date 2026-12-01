package net.majdata.majdataplay.androidcontroller;

import android.content.ComponentName;
import android.content.Context;
import android.content.pm.PackageManager;
import android.util.Log;

/**
 * Switches the manifest's default-disabled USB attach alias. While the feature is off, Android never offers or
 * launches MajdataPlay when a supported controller is attached.
 */
final class UsbAttachAlias {
    /** The activity-alias declared in the app manifest. */
    static final String ALIAS = "net.majdata.majdataplay.AndroidControllerUsbAttach";

    private UsbAttachAlias() {
    }

    /**
     * Enables or disables the alias when its state differs, without killing the app. It only reads and, when needed,
     * writes the component state; nothing else is started.
     *
     * @param context Any context of the app.
     * @param enabled Whether the feature is enabled.
     * @return True when the component state was written.
     */
    static boolean apply(Context context, boolean enabled) {
        PackageManager packages = context.getPackageManager();
        ComponentName alias = new ComponentName(context.getPackageName(), ALIAS);
        try {
            if (!needsUpdate(packages.getComponentEnabledSetting(alias), enabled)) {
                return false;
            }
            int wanted = enabled
                    ? PackageManager.COMPONENT_ENABLED_STATE_ENABLED
                    : PackageManager.COMPONENT_ENABLED_STATE_DEFAULT;
            packages.setComponentEnabledSetting(alias, wanted, PackageManager.DONT_KILL_APP);
            return true;
        }
        catch (IllegalArgumentException | SecurityException error) {
            Log.w("AndroidControllerUsb", "USB attach alias unavailable: " + error);
            return false;
        }
    }

    /**
     * Returns whether the alias state must be written. The manifest disables the alias by default, so the default state
     * and an explicit disable both count as off.
     *
     * @param current The current component state, a {@code PackageManager.COMPONENT_ENABLED_STATE_*} value.
     * @param enabled Whether the feature is enabled.
     * @return True when the alias must be enabled, or must return to its disabled default.
     */
    static boolean needsUpdate(int current, boolean enabled) {
        if (enabled) {
            return current != PackageManager.COMPONENT_ENABLED_STATE_ENABLED;
        }
        return current == PackageManager.COMPONENT_ENABLED_STATE_ENABLED;
    }
}
