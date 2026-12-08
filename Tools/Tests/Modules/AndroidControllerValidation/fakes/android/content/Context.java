package android.content;

import android.content.pm.PackageManager;

/** A JVM fake of the Android context with the members the controller sources use. */
public abstract class Context {
    /**
     * Returns the package manager.
     *
     * @return The package manager.
     */
    public abstract PackageManager getPackageManager();

    /**
     * Returns the package name of the app.
     *
     * @return The package name.
     */
    public abstract String getPackageName();
}
