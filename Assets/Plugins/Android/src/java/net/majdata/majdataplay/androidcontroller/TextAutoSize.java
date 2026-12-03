package net.majdata.majdataplay.androidcontroller;

/**
 * Chooses between uniform text auto-sizing, which Android added in API 26, and the themed fixed text size on older
 * releases. The minimum supported release is API 25, where calling the auto-size API throws
 * {@code NoSuchMethodError}. No Android dependencies, so the choice is testable on the JVM.
 */
final class TextAutoSize {
    /** The first API level with {@code TextView.setAutoSizeTextTypeUniformWithConfiguration}. */
    static final int MIN_API = 26;
    /** The smallest auto-sized text, as a fraction of the themed size. */
    static final float MIN_SCALE = .75f;

    /** The text view operations used by {@link #apply(int, Target, float)}. */
    interface Target {
        /**
         * Enables uniform auto-sizing; only called on {@link #MIN_API} and later.
         *
         * @param minPx The smallest text size in pixels.
         * @param maxPx The largest text size in pixels.
         * @param stepPx The granularity in pixels.
         */
        void autoSize(int minPx, int maxPx, int stepPx);

        /**
         * Applies a fixed text size.
         *
         * @param px The text size in pixels.
         */
        void fixedSize(float px);
    }

    private TextAutoSize() {
    }

    /**
     * Shrinks the text uniformly down to {@link #MIN_SCALE} of the themed size where the release supports it, and
     * otherwise keeps the themed size.
     *
     * @param sdk The running API level, {@code Build.VERSION.SDK_INT}.
     * @param target The text view.
     * @param themedPx The themed text size in pixels.
     * @return True when auto-sizing was enabled; false when the fixed themed size was applied.
     */
    static boolean apply(int sdk, Target target, float themedPx) {
        if (sdk < MIN_API) {
            target.fixedSize(themedPx);
            return false;
        }
        target.autoSize(Math.round(themedPx * MIN_SCALE), Math.round(themedPx), 1);
        return true;
    }
}
