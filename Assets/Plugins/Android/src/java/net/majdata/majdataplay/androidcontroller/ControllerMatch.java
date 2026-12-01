package net.majdata.majdataplay.androidcontroller;

/** The result of matching one device descriptor against a controller profile. */
final class ControllerMatch {
    /** The device is not this profile's controller. */
    static final int UNSUPPORTED = 0;
    /** The device may be this profile's controller; its strings or report descriptors need the USB permission. */
    static final int AWAITING_PERMISSION = 1;
    /** The device is this profile's controller, but its interfaces cannot be assigned unambiguously. */
    static final int AMBIGUOUS = 2;
    /** The device is this profile's controller and {@link #binding} assigns its interfaces. */
    static final int MATCH = 3;

    /** The shared unsupported result. */
    static final ControllerMatch NONE = new ControllerMatch(UNSUPPORTED, null);
    /** The shared awaiting-permission result. */
    static final ControllerMatch PERMISSION = new ControllerMatch(AWAITING_PERMISSION, null);
    /** The shared ambiguous result. */
    static final ControllerMatch AMBIGUITY = new ControllerMatch(AMBIGUOUS, null);

    /** One of {@link #UNSUPPORTED}, {@link #AWAITING_PERMISSION}, {@link #AMBIGUOUS} or {@link #MATCH}. */
    final int kind;
    /** The binding of a {@link #MATCH}, otherwise null. */
    final ControllerBinding binding;

    /**
     * Creates a result.
     *
     * @param kind The result kind.
     * @param binding The binding of a match, or null.
     */
    private ControllerMatch(int kind, ControllerBinding binding) {
        this.kind = kind;
        this.binding = binding;
    }

    /**
     * Creates a match result.
     *
     * @param binding The verified binding.
     * @return The result.
     */
    static ControllerMatch of(ControllerBinding binding) {
        return new ControllerMatch(MATCH, binding);
    }
}
