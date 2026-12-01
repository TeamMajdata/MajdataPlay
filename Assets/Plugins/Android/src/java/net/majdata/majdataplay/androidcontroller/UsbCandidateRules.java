package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/**
 * The immutable candidate rules Unity installs with {@code setEnabled(true, rules)}. Only a device that satisfies
 * every constraint of at least one rule is enumerated, described, offered for selection or asked for the USB
 * permission; every other attached device is never opened. A rule constrains an exact vendor ID, an exact product ID,
 * and an OR of normalized name prefixes matched against the product string or any interface string. No Android
 * dependency.
 */
final class UsbCandidateRules {
    /** The rules version this host understands. */
    static final int VERSION = 1;
    /** The rules that accept no device, used until Unity installs its rules. */
    static final UsbCandidateRules NONE = new UsbCandidateRules(Collections.<Rule>emptyList());

    /** The rules. */
    private final List<Rule> rules;

    /**
     * Creates a rule set.
     *
     * @param rules The rules.
     */
    private UsbCandidateRules(List<Rule> rules) {
        this.rules = Collections.unmodifiableList(new ArrayList<>(rules));
    }

    /** One rule. */
    static final class Rule {
        /** The exact vendor ID, or -1 for any. */
        final int vendorId;
        /** The exact product ID, or -1 for any. */
        final int productId;
        /** The normalized name prefixes, of which one must match; empty for no name constraint. */
        final List<String> names;

        /**
         * Creates a rule.
         *
         * @param vendorId The exact vendor ID, or -1 for any.
         * @param productId The exact product ID, or -1 for any.
         * @param names The normalized name prefixes.
         * @throws IllegalArgumentException The rule constrains nothing.
         */
        Rule(int vendorId, int productId, List<String> names) {
            if (vendorId < 0 && productId < 0 && names.isEmpty()) {
                throw new IllegalArgumentException("A candidate rule must constrain the device");
            }
            this.vendorId = vendorId;
            this.productId = productId;
            this.names = Collections.unmodifiableList(new ArrayList<>(names));
        }

        /**
         * Returns whether a device satisfies the rule.
         *
         * @param device The device; strings may be null before the permission.
         * @return True when every constraint holds.
         */
        boolean matches(UsbDeviceDescriptor device) {
            if (vendorId >= 0 && device.vendorId != vendorId) {
                return false;
            }
            if (productId >= 0 && device.productId != productId) {
                return false;
            }
            if (names.isEmpty() || hasPrefix(device.product)) {
                return true;
            }
            for (InterfaceDescriptor descriptor : device.interfaces) {
                if (hasPrefix(descriptor.name)) {
                    return true;
                }
            }
            return false;
        }

        /**
         * Returns whether a string starts with one of the prefixes after normalization.
         *
         * @param value The string, or null.
         * @return True when a prefix matches.
         */
        private boolean hasPrefix(String value) {
            if (value == null) {
                return false;
            }
            String normalized = normalize(value);
            for (String prefix : names) {
                if (normalized.startsWith(prefix)) {
                    return true;
                }
            }
            return false;
        }
    }

    /**
     * Parses the rules JSON {@code {"version":1,"rules":[{"profile":id,"vendorId":v,"productId":p,"names":[s]}]}}.
     *
     * @param json The rules JSON, or null for no rules.
     * @return The rules; {@link #NONE} for null.
     * @throws IllegalArgumentException The JSON is malformed, of another version or holds an empty rule.
     */
    static UsbCandidateRules parse(String json) {
        if (json == null) {
            return NONE;
        }
        Object root = UsbJson.parse(json);
        if (UsbJson.integer(root, "version", -1) != VERSION) {
            throw new IllegalArgumentException("Unsupported candidate rules version");
        }
        List<Rule> rules = new ArrayList<>();
        for (Object entry : UsbJson.array(root, "rules")) {
            List<String> names = new ArrayList<>();
            for (Object name : UsbJson.array(entry, "names")) {
                if (!(name instanceof String)) {
                    throw new IllegalArgumentException("A candidate name prefix is no string");
                }
                names.add(normalize((String) name));
            }
            rules.add(new Rule(UsbJson.int32(entry, "vendorId", -1), UsbJson.int32(entry, "productId", -1), names));
        }
        return new UsbCandidateRules(rules);
    }

    /**
     * Returns whether any rule accepts a device.
     *
     * @param device The device.
     * @return True for a candidate.
     */
    boolean candidate(UsbDeviceDescriptor device) {
        for (Rule rule : rules) {
            if (rule.matches(device)) {
                return true;
            }
        }
        return false;
    }

    /**
     * Returns the number of rules.
     *
     * @return The rule count.
     */
    int size() {
        return rules.size();
    }

    /**
     * Trims and lowercases a USB string like Unity's matcher does.
     *
     * @param value The string.
     * @return The normalized string.
     */
    static String normalize(String value) {
        return value.trim().toLowerCase(Locale.ROOT);
    }
}
