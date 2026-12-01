package net.majdata.majdataplay.androidcontroller;

/**
 * Checks that the render session Unity reads stays nonzero while Unity refuses the detach of an external surface it may
 * still render into, so Unity never validates the phone against two samples of the former external buffer, and that
 * it becomes zero once a detach was queued.
 */
public final class RenderSessionTest {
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
        RenderSession session = new RenderSession();
        check(session.current() == RenderSession.NONE, "the phone owns the output before a surface was accepted");
        long first = session.bound();
        check(first != RenderSession.NONE && session.current() == first, "an accepted surface publishes its session");

        // The detach supplier of ExternalDisplayController: displaySurface(null), then the session follows the result.
        boolean[] accepts = {false};
        SurfaceRetirement retirement = new SurfaceRetirement(() -> {
            session.detach(accepts[0]);
            return accepts[0];
        }, epoch -> { }, error -> {
            throw new AssertionError(error);
        });
        check(!retirement.requestDetach(1000), "Unity refuses the detach");
        check(session.current() == first, "a refused detach keeps the external session visible to Unity");
        long now = 1000;
        for (int i = 0; i < 80; i++) {
            now += retirement.nextDelay(now);
            retirement.tick(now, true);
            check(session.current() == first, "every refused retry keeps the session nonzero");
        }
        accepts[0] = true;
        now += retirement.nextDelay(now);
        retirement.tick(now, true);
        check(!retirement.detachPending() && session.current() == RenderSession.NONE,
            "the session becomes zero once Unity queued the detach");

        long second = session.bound();
        check(second != first && second != RenderSession.NONE, "a new surface publishes a new session");
        session.detach(true);
        check(session.current() == RenderSession.NONE, "an accepted detach ends it at once");
        check(new RenderSession().bound() != second, "session identifiers are process-wide");
        System.out.println("RenderSession: " + checks + " checks passed");
    }
}
