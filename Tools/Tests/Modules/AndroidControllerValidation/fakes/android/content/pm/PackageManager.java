package android.content.pm;

import android.content.ComponentName;

/** A JVM fake of the Android package manager's component state, which records every write. */
public class PackageManager {
    /** The component uses its manifest state. */
    public static final int COMPONENT_ENABLED_STATE_DEFAULT = 0;
    /** The component is explicitly enabled. */
    public static final int COMPONENT_ENABLED_STATE_ENABLED = 1;
    /** The component is explicitly disabled. */
    public static final int COMPONENT_ENABLED_STATE_DISABLED = 2;
    /** Keeps the app running after a component state change. */
    public static final int DONT_KILL_APP = 1;

    /** The current component state. */
    public int state = COMPONENT_ENABLED_STATE_DEFAULT;
    /** The number of state writes. */
    public int writes;
    /** The flags of the last write. */
    public int lastFlags;
    /** The class name of the last component read or written. */
    public String lastComponent;

    /**
     * Returns the component state.
     *
     * @param component The component.
     * @return The state.
     */
    public int getComponentEnabledSetting(ComponentName component) {
        lastComponent = component.getClassName();
        return state;
    }

    /**
     * Writes the component state.
     *
     * @param component The component.
     * @param newState The new state.
     * @param flags The write flags.
     */
    public void setComponentEnabledSetting(ComponentName component, int newState, int flags) {
        lastComponent = component.getClassName();
        state = newState;
        lastFlags = flags;
        writes++;
    }
}
