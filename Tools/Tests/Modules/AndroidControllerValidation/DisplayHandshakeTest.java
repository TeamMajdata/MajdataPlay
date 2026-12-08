package net.majdata.majdataplay.androidcontroller;

/**
 * Checks the per-route handshake: a presentation display is only offered until Unity, after suspending phone scaling,
 * authorizes exactly that offer; stale authorizations and withdrawn offers never open a window.
 */
public final class DisplayHandshakeTest {
    /** The number of passed checks. */
    private static int checks;

    /**
     * Records one check.
     *
     * @param ok Whether the check passed.
     * @param message The failure message.
     */
    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        DisplayHandshake handshake = new DisplayHandshake();
        check(handshake.pending() == 0, "nothing waits before a display is offered");
        check(!handshake.take(2), "no window opens before an offer");

        long first = handshake.offer(2);
        check(first != 0 && handshake.pending() == first, "an offered display is visible to Unity");
        check(handshake.offer(2) == first, "offering the same display again keeps its candidate");
        check(!handshake.take(2), "no window opens before Unity authorized the candidate");
        check(!handshake.authorize(0), "a zero candidate authorizes nothing");
        check(!handshake.authorize(first + 1000), "an unknown candidate authorizes nothing");

        check(handshake.authorize(first), "the offered candidate is authorized");
        check(handshake.pending() == first, "an authorized candidate stays visible until it binds");
        check(!handshake.authorize(first), "a candidate is authorized once");
        check(!handshake.take(3), "the authorization belongs to its display");
        check(handshake.take(2), "the authorized display opens its window");
        check(handshake.pending() == first, "the candidate stays visible while the window binds");
        check(!handshake.take(2), "a take consumes the authorization");
        handshake.bound();
        check(handshake.pending() == 0, "a bound route is reported through its render session instead");

        long second = handshake.offer(2);
        check(second != first, "reopening the same display needs a new candidate");
        check(!handshake.authorize(first), "the previous candidate is stale");
        check(handshake.authorize(second) && handshake.take(2), "the new candidate binds");
        handshake.closed();
        check(handshake.pending() == 0, "an abandoned bind stops Unity waiting");

        long unplugged = handshake.offer(4);
        handshake.clear();
        check(handshake.pending() == 0, "removing the display or switching output off withdraws the offer");
        check(!handshake.authorize(unplugged), "an authorization after the withdrawal is stale");
        check(!handshake.take(4), "a withdrawn offer opens no window");

        long replaced = handshake.offer(5);
        check(handshake.authorize(replaced), "the offer is authorized");
        long other = handshake.offer(6);
        check(other != replaced && handshake.pending() == other, "another display replaces the offer");
        check(!handshake.take(5), "replacing the offer drops an authorization that was not taken");
        handshake.clear();
        long afterAuthorize = handshake.offer(7);
        handshake.authorize(afterAuthorize);
        handshake.clear();
        check(handshake.pending() == 0 && !handshake.take(7), "switching output off drops an untaken authorization");
        System.out.println("DisplayHandshake: " + checks + " checks passed");
    }
}
