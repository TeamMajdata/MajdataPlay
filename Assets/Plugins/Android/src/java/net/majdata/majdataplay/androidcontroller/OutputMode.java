package net.majdata.majdataplay.androidcontroller;

/** Picks an advertised monitor mode; a requested mode is not proof of activation. */
final class OutputMode {
    /** The refresh rate requested when the saved frame rate is not a positive rate. */
    static final int DEFAULT_RATE = 60;

    private OutputMode() {
    }

    /**
     * Returns the refresh rate requested for the game frame rate.
     *
     * @param saved The saved game frame rate.
     * @return The saved rate when it is positive, such as 60, 90, 120 or 144; otherwise {@link #DEFAULT_RATE}.
     */
    static int frameRate(int saved) {
        return saved > 0 ? saved : DEFAULT_RATE;
    }

    /**
     * Returns whether a refresh rate is the requested one.
     *
     * @param actual The refresh rate in hertz.
     * @param requested The requested rate in hertz.
     * @return True when the rates differ by less than one hertz.
     */
    static boolean matches(float actual, int requested) {
        return Float.isFinite(actual) && Math.abs(actual - requested) < 1f;
    }

    /** One display mode. */
    static final class Mode {
        /** The Android mode identifier. */
        final int id;
        /** The physical width in pixels. */
        final int width;
        /** The physical height in pixels. */
        final int height;
        /** The refresh rate in hertz. */
        final float rate;

        /**
         * Creates a mode.
         *
         * @param id The Android mode identifier.
         * @param width The physical width in pixels.
         * @param height The physical height in pixels.
         * @param rate The refresh rate in hertz.
         */
        Mode(int id, int width, int height, float rate) {
            this.id = id;
            this.width = width;
            this.height = height;
            this.rate = rate;
        }

        /**
         * Returns the pixel count.
         *
         * @return The width times the height.
         */
        long pixels() {
            return (long) width * height;
        }
    }

    /**
     * Picks the mode for a requested rate, or the closest rate the monitor supplies when it cannot supply that one.
     *
     * @param current The current mode.
     * @param modes The supported modes.
     * @param requested The requested rate in hertz.
     * @return The mode of the requested rate, else the mode of {@link #fallback}, or null.
     */
    static Mode select(Mode current, Mode[] modes, int requested) {
        Mode exact = choose(current, modes, requested);
        return exact != null ? exact : fallback(current, modes, requested);
    }

    /**
     * Picks the mode of another rate when the requested rate is unavailable or was not applied: the highest supported
     * rate below the request, else the lowest supported rate above it.
     *
     * @param current The current mode.
     * @param modes The supported modes.
     * @param requested The requested rate in hertz, which is never chosen.
     * @return The fallback mode, or null when the monitor supplies no other usable rate.
     */
    static Mode fallback(Mode current, Mode[] modes, int requested) {
        Mode below = null;
        int belowRate = 0;
        Mode above = null;
        int aboveRate = Integer.MAX_VALUE;
        for (Mode mode : modes) {
            if (!Float.isFinite(mode.rate) || mode.rate <= 0 || matches(mode.rate, requested)) {
                continue;
            }
            int rate = Math.round(mode.rate);
            Mode candidate = choose(current, modes, rate);
            if (candidate == null) {
                continue;
            }
            if (rate < requested && rate > belowRate) {
                below = candidate;
                belowRate = rate;
            }
            else if (rate > requested && rate < aboveRate) {
                above = candidate;
                aboveRate = rate;
            }
        }
        return below != null ? below : above;
    }

    /**
     * Picks the mode of exactly the requested rate, keeping the cabinet's 16:9 shape or the current shape.
     *
     * @param current The current mode.
     * @param modes The supported modes.
     * @param requested The requested rate in hertz.
     * @return The current mode when it has the rate, else the largest matching mode, or null.
     */
    static Mode choose(Mode current, Mode[] modes, int requested) {
        Mode best = null;
        boolean cabinetMode = false;
        for (Mode mode : modes) {
            if (matches(mode.rate, requested) && landscapeCabinet(mode)) {
                cabinetMode = true;
            }
        }
        for (Mode mode : modes) {
            if (!matches(mode.rate, requested) || mode.width <= 0 || mode.height <= 0) {
                continue;
            }
            // A phone may initially negotiate 4:3 even when HDMI supports 16:9.
            if (cabinetMode ? !landscapeCabinet(mode)
                    : Math.abs((double) mode.width / mode.height - (double) current.width / current.height) > .03) {
                continue;
            }
            if (mode.id == current.id) {
                return mode;
            }
            boolean same = mode.width == current.width && mode.height == current.height;
            boolean bestSame = best != null && best.width == current.width && best.height == current.height;
            if (best == null || (same && !bestSame) || (same == bestSame && mode.pixels() > best.pixels())) {
                best = mode;
            }
        }
        return best;
    }

    /**
     * Returns whether a mode has the landscape 16:9 shape of the cabinet.
     *
     * @param mode The mode.
     * @return True for a 16:9 mode.
     */
    private static boolean landscapeCabinet(Mode mode) {
        return mode.width > 0 && mode.height > 0 && Math.abs((double) mode.width / mode.height - 16d / 9) < .01;
    }
}
