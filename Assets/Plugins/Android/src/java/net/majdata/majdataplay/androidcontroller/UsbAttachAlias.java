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
     * Enables or disables the alias when its state differs, without killing the app.
     *
     * @param context Any context of the app.
     * @param enabled Whether the feature is enabled.
     */
    static void apply(Context context, boolean enabled) {
        PackageManager packages = context.getPackageManager();
        ComponentName alias = new ComponentName(context.getPackageName(), ALIAS);
        int wanted = enabled
                ? PackageManager.COMPONENT_ENABLED_STATE_ENABLED
                : PackageManager.COMPONENT_ENABLED_STATE_DEFAULT;
        try {
            if (packages.getComponentEnabledSetting(alias) == wanted) {
                return;
            }
            packages.setComponentEnabledSetting(alias, wanted, PackageManager.DONT_KILL_APP);
        }
        catch (IllegalArgumentException | SecurityException error) {
            Log.w("AndroidControllerUsb", "USB attach alias unavailable: " + error);
        }
    }
}
