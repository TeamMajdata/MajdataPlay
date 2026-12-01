package net.majdata.majdataplay.androidcontroller;

import java.util.ArrayList;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * A small JSON reader and writer for the infrequent USB configuration documents Unity and Java exchange: the
 * candidate rules, the open plan and the descriptor snapshot. Objects become {@link Map}s, arrays {@link List}s,
 * numbers {@link Long}s (fractions are rejected), and {@code null} stays null. No Android dependency.
 */
final class UsbJson {
    private UsbJson() {
    }

    /**
     * Parses a document.
     *
     * @param json The document.
     * @return The root value.
     * @throws IllegalArgumentException The document is null or malformed.
     */
    static Object parse(String json) {
        if (json == null) {
            throw new IllegalArgumentException("No JSON document");
        }
        Reader reader = new Reader(json);
        Object value = reader.value();
        reader.skipWhitespace();
        if (!reader.atEnd()) {
            throw new IllegalArgumentException("Trailing JSON content at " + reader.position);
        }
        return value;
    }

    /**
     * Returns an object member.
     *
     * @param value The object.
     * @param name The member name.
     * @return The member, or null when the member is missing or the value is no object.
     */
    @SuppressWarnings("unchecked")
    static Object member(Object value, String name) {
        return value instanceof Map ? ((Map<String, Object>) value).get(name) : null;
    }

    /**
     * Returns an integer member.
     *
     * @param value The object.
     * @param name The member name.
     * @param fallback The value of a missing or null member.
     * @return The integer.
     * @throws IllegalArgumentException The member is no integer.
     */
    static long integer(Object value, String name, long fallback) {
        Object member = member(value, name);
        if (member == null) {
            return fallback;
        }
        if (!(member instanceof Long)) {
            throw new IllegalArgumentException("JSON member " + name + " is no integer");
        }
        return (Long) member;
    }

    /**
     * Returns a 32-bit integer member.
     *
     * @param value The object.
     * @param name The member name.
     * @param fallback The value of a missing or null member.
     * @return The integer.
     * @throws IllegalArgumentException The member is no 32-bit integer.
     */
    static int int32(Object value, String name, int fallback) {
        long result = integer(value, name, fallback);
        if (result < Integer.MIN_VALUE || result > Integer.MAX_VALUE) {
            throw new IllegalArgumentException("JSON member " + name + " is out of range");
        }
        return (int) result;
    }

    /**
     * Returns a Boolean member.
     *
     * @param value The object.
     * @param name The member name.
     * @param fallback The value of a missing or null member.
     * @return The Boolean.
     * @throws IllegalArgumentException The member is no Boolean.
     */
    static boolean bool(Object value, String name, boolean fallback) {
        Object member = member(value, name);
        if (member == null) {
            return fallback;
        }
        if (!(member instanceof Boolean)) {
            throw new IllegalArgumentException("JSON member " + name + " is no Boolean");
        }
        return (Boolean) member;
    }

    /**
     * Returns a string member.
     *
     * @param value The object.
     * @param name The member name.
     * @return The string, or null when missing or null.
     * @throws IllegalArgumentException The member is no string.
     */
    static String string(Object value, String name) {
        Object member = member(value, name);
        if (member == null) {
            return null;
        }
        if (!(member instanceof String)) {
            throw new IllegalArgumentException("JSON member " + name + " is no string");
        }
        return (String) member;
    }

    /**
     * Returns an array member.
     *
     * @param value The object.
     * @param name The member name.
     * @return The elements, or an empty list when missing or null.
     * @throws IllegalArgumentException The member is no array.
     */
    @SuppressWarnings("unchecked")
    static List<Object> array(Object value, String name) {
        Object member = member(value, name);
        if (member == null) {
            return Collections.emptyList();
        }
        if (!(member instanceof List)) {
            throw new IllegalArgumentException("JSON member " + name + " is no array");
        }
        return (List<Object>) member;
    }

    /**
     * Returns a byte array member written as an array of unsigned integers.
     *
     * @param value The object.
     * @param name The member name.
     * @return The bytes, or null when the member is missing or null.
     * @throws IllegalArgumentException An element is no integer from 0 to 255.
     */
    static byte[] bytes(Object value, String name) {
        if (member(value, name) == null) {
            return null;
        }
        List<Object> elements = array(value, name);
        byte[] result = new byte[elements.size()];
        for (int i = 0; i < result.length; i++) {
            Object element = elements.get(i);
            if (!(element instanceof Long) || (Long) element < 0 || (Long) element > 255) {
                throw new IllegalArgumentException("JSON member " + name + " holds no byte at " + i);
            }
            result[i] = (byte) (long) (Long) element;
        }
        return result;
    }

    /**
     * Appends a quoted string, or {@code null}.
     *
     * @param out The output.
     * @param value The string, or null.
     */
    static void quote(StringBuilder out, String value) {
        if (value == null) {
            out.append("null");
            return;
        }
        out.append('"');
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            switch (c) {
                case '"':
                    out.append("\\\"");
                    break;
                case '\\':
                    out.append("\\\\");
                    break;
                case '\n':
                    out.append("\\n");
                    break;
                case '\r':
                    out.append("\\r");
                    break;
                case '\t':
                    out.append("\\t");
                    break;
                default:
                    if (c < 0x20) {
                        out.append(String.format("\\u%04x", (int) c));
                    }
                    else {
                        out.append(c);
                    }
                    break;
            }
        }
        out.append('"');
    }

    /** A recursive descent reader. */
    private static final class Reader {
        /** The document. */
        private final String text;
        /** The read position. */
        private int position;

        /**
         * Creates a reader.
         *
         * @param text The document.
         */
        Reader(String text) {
            this.text = text;
        }

        /**
         * Returns whether the whole document was read.
         *
         * @return True at the end.
         */
        boolean atEnd() {
            return position >= text.length();
        }

        /** Skips whitespace. */
        void skipWhitespace() {
            while (!atEnd()) {
                char c = text.charAt(position);
                if (c != ' ' && c != '\t' && c != '\n' && c != '\r') {
                    return;
                }
                position++;
            }
        }

        /**
         * Reads one value.
         *
         * @return The value.
         * @throws IllegalArgumentException The value is malformed.
         */
        Object value() {
            skipWhitespace();
            if (atEnd()) {
                throw new IllegalArgumentException("Unexpected end of JSON");
            }
            char c = text.charAt(position);
            if (c == '{') {
                return object();
            }
            if (c == '[') {
                return list();
            }
            if (c == '"') {
                return string();
            }
            if (text.startsWith("true", position)) {
                position += 4;
                return Boolean.TRUE;
            }
            if (text.startsWith("false", position)) {
                position += 5;
                return Boolean.FALSE;
            }
            if (text.startsWith("null", position)) {
                position += 4;
                return null;
            }
            return number();
        }

        /**
         * Reads an object.
         *
         * @return The members in document order.
         */
        private Map<String, Object> object() {
            Map<String, Object> members = new LinkedHashMap<>();
            position++;
            skipWhitespace();
            if (!atEnd() && text.charAt(position) == '}') {
                position++;
                return members;
            }
            while (true) {
                skipWhitespace();
                if (atEnd() || text.charAt(position) != '"') {
                    throw new IllegalArgumentException("Expected a JSON member name at " + position);
                }
                String name = string();
                skipWhitespace();
                expect(':');
                members.put(name, value());
                skipWhitespace();
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated JSON object");
                }
                char c = text.charAt(position++);
                if (c == '}') {
                    return members;
                }
                if (c != ',') {
                    throw new IllegalArgumentException("Expected , or } at " + (position - 1));
                }
            }
        }

        /**
         * Reads an array.
         *
         * @return The elements.
         */
        private List<Object> list() {
            List<Object> elements = new ArrayList<>();
            position++;
            skipWhitespace();
            if (!atEnd() && text.charAt(position) == ']') {
                position++;
                return elements;
            }
            while (true) {
                elements.add(value());
                skipWhitespace();
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated JSON array");
                }
                char c = text.charAt(position++);
                if (c == ']') {
                    return elements;
                }
                if (c != ',') {
                    throw new IllegalArgumentException("Expected , or ] at " + (position - 1));
                }
            }
        }

        /**
         * Reads a string.
         *
         * @return The unescaped string.
         */
        private String string() {
            position++;
            StringBuilder out = new StringBuilder();
            while (true) {
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated JSON string");
                }
                char c = text.charAt(position++);
                if (c == '"') {
                    return out.toString();
                }
                if (c != '\\') {
                    out.append(c);
                    continue;
                }
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated JSON escape");
                }
                char escape = text.charAt(position++);
                switch (escape) {
                    case '"':
                    case '\\':
                    case '/':
                        out.append(escape);
                        break;
                    case 'b':
                        out.append('\b');
                        break;
                    case 'f':
                        out.append('\f');
                        break;
                    case 'n':
                        out.append('\n');
                        break;
                    case 'r':
                        out.append('\r');
                        break;
                    case 't':
                        out.append('\t');
                        break;
                    case 'u':
                        if (position + 4 > text.length()) {
                            throw new IllegalArgumentException("Truncated JSON unicode escape");
                        }
                        out.append((char) Integer.parseInt(text.substring(position, position + 4), 16));
                        position += 4;
                        break;
                    default:
                        throw new IllegalArgumentException("Unknown JSON escape \\" + escape);
                }
            }
        }

        /**
         * Reads an integer.
         *
         * @return The integer.
         */
        private Long number() {
            int start = position;
            if (!atEnd() && text.charAt(position) == '-') {
                position++;
            }
            while (!atEnd() && Character.isDigit(text.charAt(position))) {
                position++;
            }
            if (position == start || (position == start + 1 && text.charAt(start) == '-')) {
                throw new IllegalArgumentException("Unexpected JSON content at " + start);
            }
            if (!atEnd() && (text.charAt(position) == '.' || text.charAt(position) == 'e'
                    || text.charAt(position) == 'E')) {
                throw new IllegalArgumentException("Fractional JSON numbers are not supported at " + start);
            }
            return Long.parseLong(text.substring(start, position));
        }

        /**
         * Consumes an expected character.
         *
         * @param expected The character.
         */
        private void expect(char expected) {
            if (atEnd() || text.charAt(position) != expected) {
                throw new IllegalArgumentException("Expected " + expected + " at " + position);
            }
            position++;
        }
    }
}
