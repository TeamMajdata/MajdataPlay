package net.majdata.majdataplay.androidcontroller;

import java.util.Locale;
import java.util.Map;

/** Checks the localized dashboard text delivered by Unity and the flat JSON reader behind it. */
public final class DashboardTextCatalogTest {
    /** The number of checks run. */
    private static int checks;

    /**
     * Counts one check and fails when its condition is false.
     *
     * @param value The checked condition.
     * @param label The check description.
     */
    private static void check(boolean value, String label) {
        checks++;
        if (!value) {
            throw new AssertionError(label);
        }
    }

    /**
     * Runs the checks.
     *
     * @param args Unused.
     */
    public static void main(String[] args) {
        String json = "{\"MAJTEXT_ANDROID_CONTROLLER_DASHBOARD\":\"Dashboard\","
            + "\"MAJTEXT_ANDROID_CONTROLLER_A11Y_WIDGET_POSITION\":\"{0}, {1} by {2}\","
            + "\"MAJTEXT_ANDROID_CONTROLLER_CONNECTED\":\"Connected \\u2713\","
            + "\"MAJTEXT_ANDROID_CONTROLLER_EDIT_HINT\":\"Line\\nTab\\t\\\"quoted\\\" back\\\\slash \\/\"}";
        DashboardTextCatalog catalog = DashboardTextCatalog.parse("ja-JP", json);
        check("Dashboard".equals(catalog.get("DASHBOARD")), "A delivered key resolves to its text");
        check("Connected \u2713".equals(catalog.get("CONNECTED")), "Unicode escapes are decoded");
        check("Line\nTab\t\"quoted\" back\\slash /".equals(catalog.get("EDIT_HINT")), "Standard escapes are decoded");
        check("MAJTEXT_ANDROID_CONTROLLER_SAVE".equals(catalog.get("SAVE")), "A missing key shows the full key, like Unity");
        check("Song, 4 by 2".equals(catalog.format("A11Y_WIDGET_POSITION", "Song", 4, 2)), "Placeholders are replaced");
        check("Song, {1} by {2}".equals(catalog.format("A11Y_WIDGET_POSITION", "Song")), "Missing arguments keep their placeholder");
        check("Connected \u2713".equals(catalog.status(ControllerStatus.CONNECTED)), "Status codes resolve through their key");
        check(Locale.JAPAN.equals(catalog.locale()), "The language tag selects the formatting locale");
        check(!catalog.isEmpty(), "A delivered catalog is not empty");
        check(catalog.has("DASHBOARD") && !catalog.has("SAVE") && !DashboardTextCatalog.EMPTY.has("DASHBOARD"),
            "Only delivered keys are present, so an unlabelled control can wait for its text");
        DashboardTextCatalog switching = DashboardTextCatalog.parse("zh-TW",
            "{\"MAJTEXT_ANDROID_CONTROLLER_SWITCH_TO_EXTERNAL\":\"\\u5207\\u63db\\u5230\\u5916\\u63a5\\u986f\\u793a\\u5668\"}");
        check(switching.has("SWITCH_TO_EXTERNAL")
            && "切換到外接顯示器".equals(switching.get("SWITCH_TO_EXTERNAL")),
            "The switch-to-external label decodes from the delivered catalog");

        for (String malformed : new String[]{null, "", "[]", "{", "{\"a\":}", "{\"a\":\"b\"", "{\"a\":{\"b\":\"c\"}}",
            "{\"a\":\"\\x\"}", "{\"a\":\"\\u12\"}", "{\"a\":\"b\"} trailing", "{\"a\" \"b\"}", "{\"a\":nope}"}) {
            check(DashboardTextCatalog.parse("en-US", malformed) == DashboardTextCatalog.EMPTY, "Malformed catalog is rejected: " + malformed);
        }
        check(DashboardTextCatalog.EMPTY.isEmpty(), "The empty catalog has no text");
        check(Locale.ROOT.equals(DashboardTextCatalog.EMPTY.locale()), "The empty catalog formats with the root locale");

        DashboardTextCatalog keys = DashboardTextCatalog.parse("en-US", "{}");
        for (int code = ControllerStatus.WAITING_FOR_CONTROLLER; code <= ControllerStatus.DISPLAY_BACKEND_UNAVAILABLE; code++) {
            String text = keys.status(code);
            check(text.startsWith(DashboardTextCatalog.PREFIX) && text.length() > DashboardTextCatalog.PREFIX.length(),
                "Status " + code + " has a catalog key");
            check(text.equals(DashboardTextCatalog.PREFIX + ControllerStatus.key(code)), "Status " + code + " maps to its key");
        }
        check(keys.status(-1).equals(keys.status(ControllerStatus.WAITING_FOR_CONTROLLER)), "Unknown status codes fall back");

        Map<String, String> members = FlatJson.parse("{ \"n\" : 1.5e3 , \"t\":true, \"z\":null }");
        check(members != null && "1.5e3".equals(members.get("n")) && "true".equals(members.get("t")), "Literals are kept as text");
        check(members.containsKey("z") && members.get("z") == null, "Null values are kept as null");
        String written = FlatJson.write(Map.of("k", "a\"b\\c\nd\u0001"));
        check("a\"b\\c\nd\u0001".equals(FlatJson.parse(written).get("k")), "Written strings read back unchanged");
        System.out.println("PASS: " + checks + " dashboard text catalog checks");
    }
}
