package net.majdata.majdataplay.androidcontroller;

import java.util.Collections;
import java.util.Locale;
import java.util.Map;

/**
 * The localized dashboard and status text that Unity resolves from its language files and delivers through
 * {@link AndroidControllerBridge#setDashboardText(String, String)}. Java holds no user-visible text of its own: a key
 * Unity did not deliver is shown as the key itself, matching Unity's own lookup of a missing translation.
 */
final class DashboardTextCatalog {
    /** The prefix of every dashboard localization key. */
    static final String PREFIX = "MAJTEXT_ANDROID_CONTROLLER_";
    /** The catalog before Unity delivered any text. */
    static final DashboardTextCatalog EMPTY = new DashboardTextCatalog("", Collections.emptyMap());

    /** The BCP 47 language tag. */
    private final String languageTag;
    /** The resolved strings by full localization key. */
    private final Map<String, String> strings;
    /** The locale used for number and date formatting. */
    private final Locale locale;

    /**
     * Creates a catalog.
     *
     * @param languageTag The BCP 47 language tag.
     * @param strings The resolved strings by full localization key.
     */
    private DashboardTextCatalog(String languageTag, Map<String, String> strings) {
        this.languageTag = languageTag;
        this.strings = strings;
        this.locale = languageTag.isEmpty() ? Locale.ROOT : Locale.forLanguageTag(languageTag);
    }

    /**
     * Parses a catalog delivered by Unity.
     *
     * @param languageTag The BCP 47 language tag used for number and date formatting.
     * @param catalogJson A flat JSON object mapping full localization keys to resolved strings.
     * @return The catalog, or {@link #EMPTY} when the document is malformed.
     */
    static DashboardTextCatalog parse(String languageTag, String catalogJson) {
        Map<String, String> strings = FlatJson.parse(catalogJson);
        if (strings == null) {
            return EMPTY;
        }
        strings.values().removeIf(value -> value == null);
        return new DashboardTextCatalog(languageTag == null ? "" : languageTag, Collections.unmodifiableMap(strings));
    }

    /**
     * Returns the text of a dashboard key.
     *
     * @param suffix The key suffix after {@link #PREFIX}.
     * @return The delivered text, or the full key when Unity did not deliver it.
     */
    String get(String suffix) {
        String key = PREFIX + suffix;
        String value = strings.get(key);
        return value == null ? key : value;
    }

    /**
     * Returns whether Unity delivered the text of a dashboard key, so a control labelled with it can be shown.
     *
     * @param suffix The key suffix after {@link #PREFIX}.
     * @return True when the catalog holds the key.
     */
    boolean has(String suffix) {
        return strings.containsKey(PREFIX + suffix);
    }

    /**
     * Returns the text of a status code.
     *
     * @param status A {@link ControllerStatus} code.
     * @return The delivered status text.
     */
    String status(int status) {
        return get(ControllerStatus.key(status));
    }

    /**
     * Returns the text of a dashboard key with its {@code {0}}, {@code {1}} … placeholders replaced, as C# composite
     * formatting does for plain arguments.
     *
     * @param suffix The key suffix after {@link #PREFIX}.
     * @param args The placeholder values.
     * @return The formatted text.
     */
    String format(String suffix, Object... args) {
        String template = get(suffix);
        StringBuilder out = new StringBuilder(template.length() + 16);
        for (int i = 0; i < template.length(); i++) {
            char c = template.charAt(i);
            if (c == '{') {
                int close = template.indexOf('}', i + 1);
                if (close > i + 1) {
                    String index = template.substring(i + 1, close);
                    if (index.matches("\\d{1,2}")) {
                        int n = Integer.parseInt(index);
                        if (n < args.length) {
                            out.append(args[n]);
                            i = close;
                            continue;
                        }
                    }
                }
            }
            out.append(c);
        }
        return out.toString();
    }

    /**
     * Returns the locale for number and date formatting.
     *
     * @return The locale of the language tag, or {@link Locale#ROOT} without one.
     */
    Locale locale() {
        return locale;
    }

    /**
     * Returns the language tag.
     *
     * @return The BCP 47 tag, or an empty string.
     */
    String languageTag() {
        return languageTag;
    }

    /**
     * Returns whether Unity delivered any text.
     *
     * @return False for {@link #EMPTY}.
     */
    boolean isEmpty() {
        return strings.isEmpty();
    }
}
