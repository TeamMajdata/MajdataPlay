package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicLong;

/**
 * The per-route handshake that lets Unity suspend phone scaling before an external display takes its output. No
 * Android dependencies.
 *
 * <p>A detected presentation display is first only <em>offered</em> under a fresh candidate identifier. Unity reads
 * the identifier through {@link #pending()}, suspends phone scaling and authorizes it; only then may the display owner
 * <em>take</em> the authorization and open the external window. The identifier stays visible through {@link #pending()}
 * while that window binds, so Unity keeps phone scaling suspended until the bind either published a render session
 * ({@link #bound()}) or was abandoned ({@link #closed()}). A take consumes the authorization: reopening a window, for
 * example after a pause or a failed route, needs a new candidate and a new authorization.
 *
 * <p>Candidate identifiers are process-wide, never zero, and unrelated to render session identifiers. Every method
 * except {@link #pending()} runs on the Android UI thread.
 */
final class DisplayHandshake {
    /** The display identifier of no display. */
    static final int NO_DISPLAY = -1;
    /** The source of candidate identifiers; process-wide so that no recreated controller reuses one. */
    private static final AtomicLong IDS = new AtomicLong();

    /** The offered candidate that waits for Unity's authorization, or zero. */
    private long offered;
    /** The display of {@link #offered}, or {@link #NO_DISPLAY}. */
    private int offeredDisplay = NO_DISPLAY;
    /** The authorized candidate that was not taken yet, or zero. */
    private long authorized;
    /** The display of {@link #authorized}, or {@link #NO_DISPLAY}. */
    private int authorizedDisplay = NO_DISPLAY;
    /** The taken candidate whose window is binding, or zero. */
    private long binding;
    /** The candidate Unity sees: offered, authorized or binding, or zero. */
    private volatile long visible;

    /**
     * Offers a display to Unity. Offering the display of the current offer keeps its identifier; any other display
     * replaces the offer and drops an authorization that was not taken.
     *
     * @param displayId The presentation display.
     * @return The candidate identifier.
     */
    long offer(int displayId) {
        if (offered != 0 && offeredDisplay == displayId) {
            return offered;
        }
        offered = IDS.incrementAndGet();
        offeredDisplay = displayId;
        authorized = 0;
        authorizedDisplay = NO_DISPLAY;
        publish();
        return offered;
    }

    /**
     * Accepts Unity's authorization of the current offer. A stale identifier, of a replaced or withdrawn offer, is
     * ignored.
     *
     * @param candidate The identifier Unity read from {@link #pending()}.
     * @return True when the offer was authorized.
     */
    boolean authorize(long candidate) {
        if (candidate == 0 || candidate != offered) {
            return false;
        }
        authorized = offered;
        authorizedDisplay = offeredDisplay;
        offered = 0;
        offeredDisplay = NO_DISPLAY;
        publish();
        return true;
    }

    /**
     * Consumes the authorization of a display before its window opens.
     *
     * @param displayId The presentation display.
     * @return True when Unity authorized this display; its identifier stays visible until {@link #bound()} or
     *         {@link #closed()}.
     */
    boolean take(int displayId) {
        if (authorized == 0 || authorizedDisplay != displayId) {
            return false;
        }
        binding = authorized;
        authorized = 0;
        authorizedDisplay = NO_DISPLAY;
        publish();
        return true;
    }

    /** Records that the binding window published its render session, which now tells Unity about the route. */
    void bound() {
        binding = 0;
        publish();
    }

    /** Records that the external window closed; a bind still in progress is abandoned. */
    void closed() {
        binding = 0;
        publish();
    }

    /** Withdraws every offer and authorization, for example when output is switched off or the display is removed. */
    void clear() {
        offered = 0;
        offeredDisplay = NO_DISPLAY;
        authorized = 0;
        authorizedDisplay = NO_DISPLAY;
        binding = 0;
        publish();
    }

    /**
     * Returns the candidate Unity must hold phone scaling for. Any thread.
     *
     * @return The offered, authorized or binding candidate, or zero.
     */
    long pending() {
        return visible;
    }

    /** Publishes the candidate Unity sees. */
    private void publish() {
        if (offered != 0) {
            visible = offered;
        }
        else if (authorized != 0) {
            visible = authorized;
        }
        else {
            visible = binding;
        }
    }
}
