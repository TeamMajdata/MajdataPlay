package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.TreeSet;

/**
 * The immutable candidate rules Unity installs with {@code setEnabled(true, rules)}. Only a device that satisfies
 * every constraint of at least one rule is enumerated, described, offered for selection or asked for the USB
 * permission; every other attached device is never opened. A rule constrains an exact vendor ID, an exact product ID,
 * and an OR of normalized name prefixes matched against the product string or any interface string. A rule with an
 * exact vendor and product ID may also name the HID interfaces whose report descriptors the probe may read by briefly
 * claiming the interface when the kernel's HID driver owns it; see {@link #forcedProbeInterfaces}. No Android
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
         * The HID interfaces whose report descriptors a probe may read by claiming them, in ascending order without
         * duplicates; always empty unless the rule names an exact vendor and product ID.
         */
        final Set<Integer> hidProbeInterfaces;

        /**
         * Creates a rule without forced HID probes.
         *
         * @param vendorId The exact vendor ID, or -1 for any.
         * @param productId The exact product ID, or -1 for any.
         * @param names The normalized name prefixes.
         * @throws IllegalArgumentException The rule constrains nothing.
         */
        Rule(int vendorId, int productId, List<String> names) {
            this(vendorId, productId, names, Collections.<Integer>emptySet());
        }

        /**
         * Creates a rule.
         *
         * @param vendorId The exact vendor ID, or -1 for any.
         * @param productId The exact product ID, or -1 for any.
         * @param names The normalized name prefixes.
         * @param hidProbeInterfaces The HID interfaces a probe may claim to read their report descriptors; ignored
         *                           unless both the vendor and the product ID are exact.
         * @throws IllegalArgumentException The rule constrains nothing, or an interface number is outside 0 to 255.
         */
        Rule(int vendorId, int productId, List<String> names, Set<Integer> hidProbeInterfaces) {
            if (vendorId < 0 && productId < 0 && names.isEmpty()) {
                throw new IllegalArgumentException("A candidate rule must constrain the device");
            }
            Set<Integer> probes = new TreeSet<>();
            for (int id : hidProbeInterfaces) {
                if (id < 0 || id > 255) {
                    throw new IllegalArgumentException("A forced HID probe interface must be 0 to 255");
                }
                probes.add(id);
            }
            this.vendorId = vendorId;
            this.productId = productId;
            this.names = Collections.unmodifiableList(new ArrayList<>(names));
            // Only an exact device may have an interface claimed for a probe; a broader rule never grants it.
            this.hidProbeInterfaces = vendorId >= 0 && productId >= 0
                ? Collections.unmodifiableSet(probes) : Collections.<Integer>emptySet();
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
     * Parses the rules JSON {@code {"version":1,"rules":[{"profile":id,"vendorId":v,"productId":p,"names":[s]}]}}. A
     * rule may add the optional {@code "hidProbeInterfaces":[n]}; it is honored only for an exact vendor and product
     * ID.
     *
     * @param json The rules JSON, or null for no rules.
     * @return The rules; {@link #NONE} for null.
     * @throws IllegalArgumentException The JSON is malformed, of another version, holds an empty rule or a forced HID
     *                                  probe interface that is no integer from 0 to 255.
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
            Set<Integer> probes = new TreeSet<>();
            for (Object id : UsbJson.array(entry, "hidProbeInterfaces")) {
                if (!(id instanceof Long) || (Long) id < 0 || (Long) id > 255) {
                    throw new IllegalArgumentException("A forced HID probe interface must be an integer from 0 to 255");
                }
                probes.add(((Long) id).intValue());
            }
            rules.add(new Rule(UsbJson.int32(entry, "vendorId", -1), UsbJson.int32(entry, "productId", -1), names,
                probes));
        }
        return new UsbCandidateRules(rules);
    }

    /**
     * Returns the HID interfaces a probe of a device may claim to read their report descriptors: the union over every
     * rule with an exact vendor and product ID that the device satisfies. Any other device gets none, so no interface
     * of it is ever claimed for a probe.
     *
     * @param device The device.
     * @return The interface numbers in ascending order; empty for none.
     */
    Set<Integer> forcedProbeInterfaces(UsbDeviceDescriptor device) {
        Set<Integer> probes = new TreeSet<>();
        for (Rule rule : rules) {
            if (!rule.hidProbeInterfaces.isEmpty() && rule.vendorId == device.vendorId
                && rule.productId == device.productId && rule.matches(device)) {
                probes.addAll(rule.hidProbeInterfaces);
            }
        }
        return Collections.unmodifiableSet(probes);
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
