package android.util;

/** A JVM fake of the Android log that prints to standard error. */
public final class Log {
    private Log() {
    }

    /**
     * Logs a warning.
     *
     * @param tag The tag.
     * @param message The message.
     * @return Zero.
     */
    public static int w(String tag, String message) {
        System.err.println("W/" + tag + ": " + message);
        return 0;
    }

    /**
     * Logs an informational message.
     *
     * @param tag The tag.
     * @param message The message.
     * @return Zero.
     */
    public static int i(String tag, String message) {
        System.out.println("I/" + tag + ": " + message);
        return 0;
    }
}
