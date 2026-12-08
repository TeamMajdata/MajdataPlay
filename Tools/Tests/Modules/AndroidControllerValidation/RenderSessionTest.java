package net.majdata.majdataplay.androidcontroller;

/**
 * Checks that the render session Unity reads stays positive while Unity refuses the detach of an external surface it
 * may still render into, so Unity never validates the phone against two samples of the former external buffer, that it
 * reads {@link RenderSession#RETURNING} once a detach was queued, and zero only after the phone surface was confirmed.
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
        }, () -> false, epoch -> { }, error -> {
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
        check(!retirement.detachPending() && session.current() == RenderSession.RETURNING && session.returning(),
            "the session reads RETURNING once Unity queued the detach");
        check(session.phoneReady() && session.current() == RenderSession.NONE && !session.returning(),
            "the confirmed phone surface hands the output to the phone");
        check(!session.phoneReady() && session.current() == RenderSession.NONE, "a repeated confirmation changes nothing");

        long second = session.bound();
        check(second > RenderSession.NONE && second != first, "a new surface publishes a new positive session");
        check(!session.phoneReady() && session.current() == second, "a phone confirmation never ends an external session");
        session.detach(true);
        check(session.current() == RenderSession.RETURNING, "an accepted detach starts the return at once");
        long third = session.bound();
        check(third > second && session.current() == third && !session.phoneReady(),
            "a surface bound while returning owns the output, and a late phone confirmation changes nothing");
        session.detach(false);
        check(session.current() == third, "a refused detach keeps the session");
        check(new RenderSession().bound() != third, "session identifiers are process-wide");
        System.out.println("RenderSession: " + checks + " checks passed");
    }
}
