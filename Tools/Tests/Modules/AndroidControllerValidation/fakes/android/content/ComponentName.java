package android.content;

/** A JVM fake of the Android component name: a package and a class name. */
public final class ComponentName {
    /** The package name. */
    private final String packageName;
    /** The class name. */
    private final String className;

    /**
     * Creates a component name.
     *
     * @param packageName The package name.
     * @param className The class name.
     */
    public ComponentName(String packageName, String className) {
        this.packageName = packageName;
        this.className = className;
    }

    /**
     * Returns the class name.
     *
     * @return The class name.
     */
    public String getClassName() {
        return className;
    }

    /**
     * Returns the package name.
     *
     * @return The package name.
     */
    public String getPackageName() {
        return packageName;
    }
}
