package net.majdata.majdataplay.androidcontroller;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.Set;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import java.util.stream.Stream;

/**
 * Checks that the dashboard presentation lives in the AndroidControllerDashboard Android library: every theme attribute
 * that {@code DashboardTheme} resolves is declared and styled, layouts only use declared attributes, the USB device
 * filter lists exactly the supported controllers, and the dashboard Java sources hold no hardcoded user-visible text,
 * colors or Android preference store.
 */
public final class DashboardThemeResourceTest {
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
     * Reads a text file.
     *
     * @param path The file.
     * @return The text.
     * @throws IOException The file cannot be read.
     */
    private static String read(Path path) throws IOException {
        return new String(Files.readAllBytes(path), StandardCharsets.UTF_8);
    }

    /**
     * Returns every first capture group of a pattern.
     *
     * @param pattern The pattern.
     * @param text The searched text.
     * @return The captures in order, without duplicates.
     */
    private static Set<String> all(String pattern, String text) {
        Set<String> result = new LinkedHashSet<>();
        Matcher matcher = Pattern.compile(pattern).matcher(text);
        while (matcher.find()) {
            result.add(matcher.group(1));
        }
        return result;
    }

    /**
     * Runs the checks.
     *
     * @param args The repository root; the current directory when omitted.
     * @throws IOException A resource cannot be read.
     */
    public static void main(String[] args) throws IOException {
        Path root = Paths.get(args.length > 0 ? args[0] : ".");
        Path res = root.resolve("Assets/Plugins/Android/AndroidControllerDashboard.androidlib/src/main/res");
        Path sources = root.resolve("Assets/Plugins/Android/src/java/net/majdata/majdataplay/androidcontroller");

        Set<String> declared = all("<attr name=\"([^\"]+)\"", read(res.resolve("values/attrs.xml")));
        String styles = read(res.resolve("values/styles.xml"));
        check(styles.contains("<style name=\"AndroidControllerDashboard\""), "The dashboard theme style exists");
        Set<String> styled = all("<item name=\"([^\"]+)\"", styles);
        check(!declared.isEmpty(), "Theme attributes are declared");
        for (String attribute : declared) {
            check(styled.contains(attribute), "The dashboard style gives " + attribute + " a value");
        }
        Set<String> colors = all("<color name=\"([^\"]+)\"", read(res.resolve("values/colors.xml")));
        Set<String> dimens = all("<dimen name=\"([^\"]+)\"", read(res.resolve("values/dimens.xml")));
        for (String color : all("@color/([A-Za-z0-9_]+)", styles)) {
            check(colors.contains(color), "Styled color " + color + " exists");
        }
        for (String dimen : all("@dimen/([A-Za-z0-9_]+)", styles)) {
            check(dimens.contains(dimen), "Styled dimension " + dimen + " exists");
        }

        Set<String> resolved = all("R\\.styleable\\.AndroidControllerDashboard_([A-Za-z0-9]+)", read(sources.resolve("DashboardTheme.java")));
        check(resolved.size() >= 30, "DashboardTheme resolves the theme attributes");
        for (String attribute : resolved) {
            check(declared.contains(attribute), "DashboardTheme attribute " + attribute + " is declared in attrs.xml");
            check(styled.contains(attribute), "DashboardTheme attribute " + attribute + " is styled");
        }

        List<Path> resourceFiles = new ArrayList<>();
        try (Stream<Path> files = Files.walk(res)) {
            files.filter(path -> path.toString().endsWith(".xml")).forEach(resourceFiles::add);
        }
        for (Path file : resourceFiles) {
            for (String attribute : all("\\?attr/([A-Za-z0-9]+)", read(file))) {
                check(declared.contains(attribute), file.getFileName() + " uses declared attribute " + attribute);
            }
        }

        String filter = read(res.resolve("xml/device_filter.xml"));
        List<String> devices = new ArrayList<>(all("<usb-device ([^/]+)/>", filter));
        check(devices.size() == 2, "The USB device filter lists two controllers");
        check(filter.contains("vendor-id=\"3235\" product-id=\"33\""), "The filter lists the Oniimai IO4 identity");
        check(filter.contains("vendor-id=\"3727\" product-id=\"4644\""), "The filter lists the Maimoller identity");

        Pattern literalText = Pattern.compile("(setText|setContentDescription|setTitle|setHint)\\(\\s*\"[^\"]*[A-Za-z]");
        Pattern literalToast = Pattern.compile("makeText\\([^,]+,\\s*\"");
        Pattern hexColor = Pattern.compile("0x[0-9a-fA-F]{8}|Color\\.rgb|Color\\.argb|Color\\.parseColor");
        String[] dashboard = {"DashboardView.java", "DashboardWidget.java", "DashboardUi.java", "SensorBoard.java",
            "DashboardTheme.java", "ExternalDisplayController.java"};
        for (String name : dashboard) {
            String text = read(sources.resolve(name));
            check(!literalText.matcher(text).find(), name + " passes no hardcoded text to a view");
            check(!literalToast.matcher(text).find(), name + " shows no hardcoded toast");
            check(!hexColor.matcher(text).find(), name + " holds no hardcoded colors");
            check(!text.toLowerCase(java.util.Locale.ROOT).contains("oniimai"), name + " holds no fork branding");
        }
        try (Stream<Path> files = Files.list(sources)) {
            for (Path file : (Iterable<Path>) files.filter(path -> path.toString().endsWith(".java"))::iterator) {
                check(!read(file).contains("SharedPreferences"), file.getFileName() + " uses no Android preference store");
            }
        }
        System.out.println("PASS: " + checks + " dashboard theme and resource checks");
    }
}
