package net.majdata.majdataplay.androidcontroller;

import java.util.concurrent.atomic.AtomicInteger;
import java.util.concurrent.atomic.AtomicLong;

/**
 * Checks the dashboard diagnostics Unity publishes: tokens only for the live external dashboard, stale tokens and
 * bindings rejected, local clearing on deactivation, P1 at managed slot 9 projected to dashboard bit 8, all 34
 * sensors, side-effect-free reads, and expiry at Unity's deadlines even while Unity stalls.
 */
public final class DashboardDiagnosticsTest {
    private static int checks;

    private static void check(boolean ok, String message) {
        checks++;
        if (!ok) {
            throw new AssertionError(message + " (#" + checks + ")");
        }
    }

    public static void main(String[] args) {
        AtomicLong binding = new AtomicLong(4);
        AtomicInteger transport = new AtomicInteger(ControllerStatus.CONNECTING);
        DashboardDiagnostics diagnostics = new DashboardDiagnostics(binding::get, transport::get);
        DashboardInputSource source = diagnostics;

        // Without a dashboard nothing is accepted and the transport status shows.
        check(diagnostics.token() == 0, "no token without a dashboard");
        check(!diagnostics.publish(0, 4, 1, 1, 3, ControllerStatus.CONNECTED, 100, 100), "a zero token is rejected");
        check(source.status() == ControllerStatus.CONNECTING && !source.lightsConnected(),
                "the transport status shows until Unity published");
        long[] frame = source.diagnostic(0);
        check(frame[0] == 0 && frame[1] == 0 && frame[2] == 0 && frame[3] == 0, "an empty frame without a snapshot");

        // Activation issues a token; a full snapshot of all 34 sensors and P1 is accepted for it.
        source.dashboardActive(true);
        long token = diagnostics.token();
        check(token != 0, "a shown dashboard has a token");
        long allSensors = (1L << 34) - 1;
        int buttons = 0xFF | (1 << DashboardDiagnostics.P1_SLOT);
        int flags = DashboardDiagnostics.FLAG_TOUCH | DashboardDiagnostics.FLAG_BUTTONS | DashboardDiagnostics.FLAG_LIGHTS;
        check(diagnostics.publish(token, 4, allSensors | (1L << 40), buttons, flags, ControllerStatus.CONNECTED, 500,
                600), "the live token's snapshot is accepted");
        frame = source.diagnostic(100);
        check(frame[1] == allSensors, "all 34 physical sensors are kept; bits beyond them are dropped");
        check(frame[0] == (0xFF | (1L << DashboardDiagnostics.P1_BIT)), "P1 at slot 9 is shown at dashboard bit 8");
        check(frame[2] == 0 && frame[3] == 3, "connection flags without a gate");
        check(source.status() == ControllerStatus.CONNECTED && source.lightsConnected(), "status and lamp state");
        long[] again = source.diagnostic(100);
        check(again[0] == frame[0] && again[1] == frame[1], "reads are side-effect free");

        // Expiry at Unity's deadlines, per source, even when Unity stalls.
        frame = source.diagnostic(550);
        check(frame[1] == 0 && frame[0] != 0 && frame[3] == 2, "touch expires at its deadline first");
        frame = source.diagnostic(700);
        check(frame[0] == 0 && frame[1] == 0 && frame[3] == 0, "buttons expire at theirs");

        // Unity publishes each source's capture time plus 500 ms: a touch captured at 1500 ms is shown through
        // 2000 ms inclusive and expired from 2001 ms.
        check(diagnostics.publish(token, 4, 1, 1, flags, ControllerStatus.CONNECTED, 1500 + 500, 1500 + 500),
                "a snapshot with capture deadlines is accepted");
        check(source.diagnostic(2000)[1] == 1 && (source.diagnostic(2000)[3] & 1) != 0,
                "a touch captured at 1500 ms is valid at 2000 ms");
        check(source.diagnostic(2001)[1] == 0 && (source.diagnostic(2001)[3] & 1) == 0, "and expired at 2001 ms");


        // The gate flag and a refined status.
        diagnostics.publish(token, 4, 0, 0, DashboardDiagnostics.FLAG_GATED, ControllerStatus.RELEASE_INPUTS, 900, 900);
        check(source.diagnostic(800)[2] == 1 && source.status() == ControllerStatus.RELEASE_INPUTS,
                "the neutral gate and its status");

        // Stale tokens and bindings are rejected.
        check(!diagnostics.publish(token + 1, 4, 1, 0, 1, 6, 900, 900), "a stale token is rejected");
        check(!diagnostics.publish(token, 3, 1, 0, 1, 6, 900, 900), "a stale binding is rejected");
        binding.set(5);
        check(source.status() == ControllerStatus.CONNECTING && source.diagnostic(800)[3] == 0,
                "a snapshot of an ended binding is not shown");

        // Deactivation clears locally; a recreated dashboard gets a new token and needs a new snapshot.
        diagnostics.publish(token, 5, 1, 1, 3, ControllerStatus.CONNECTED, 900, 900);
        source.dashboardActive(false);
        check(diagnostics.token() == 0 && source.diagnostic(800)[1] == 0, "deactivation clears the snapshot");
        check(!diagnostics.publish(token, 5, 1, 1, 3, ControllerStatus.CONNECTED, 900, 900),
                "a snapshot for a removed dashboard is rejected");
        source.dashboardActive(true);
        check(diagnostics.token() != token && diagnostics.token() != 0, "a recreated dashboard gets a new token");
        check(source.diagnostic(800)[1] == 0, "and shows nothing until Unity published for it");
        check(DashboardDiagnostics.project(1 << 8) == 0 && DashboardDiagnostics.project(1 << 10) == 0,
                "slots outside the ring and P1 are not shown");
        System.out.println("PASS: " + checks + " dashboard diagnostics checks");
    }
}
