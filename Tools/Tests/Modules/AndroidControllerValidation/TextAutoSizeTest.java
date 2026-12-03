package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.List;

/**
 * Checks that the default dashboard's sensor widget never calls the API 26 auto-size method on API 25, the minimum
 * supported release, and keeps the themed text size there.
 */
public final class TextAutoSizeTest {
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

    /** A text view that records the sizing calls. */
    private static final class RecordingText implements TextAutoSize.Target {
        /** The recorded calls. */
        final List<String> calls = new ArrayList<>();

        @Override
        public void autoSize(int minPx, int maxPx, int stepPx) {
            calls.add("auto " + minPx + " " + maxPx + " " + stepPx);
        }

        @Override
        public void fixedSize(float px) {
            calls.add("fixed " + px);
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        boolean sensors = false;
        for (DashboardLayout.Item item : DashboardLayout.defaults().items()) {
            sensors |= DashboardLayout.SENSORS.equals(item.type);
        }
        check(sensors, "the default dashboard constructs the sensor widget");

        RecordingText api25 = new RecordingText();
        check(!TextAutoSize.apply(25, api25, 28f), "API 25 does not auto-size");
        check(api25.calls.equals(List.of("fixed 28.0")), "API 25 keeps the themed size only: " + api25.calls);

        RecordingText api26 = new RecordingText();
        check(TextAutoSize.apply(26, api26, 28f), "API 26 auto-sizes");
        check(api26.calls.equals(List.of("auto 21 28 1")), "API 26 shrinks to three quarters: " + api26.calls);

        RecordingText api35 = new RecordingText();
        TextAutoSize.apply(35, api35, 30f);
        check(api35.calls.equals(List.of("auto 23 30 1")), "later releases auto-size too: " + api35.calls);
        check(TextAutoSize.MIN_API == 26, "auto-sizing starts at API 26");
        System.out.println("TextAutoSize: " + checks + " checks passed");
    }
}
