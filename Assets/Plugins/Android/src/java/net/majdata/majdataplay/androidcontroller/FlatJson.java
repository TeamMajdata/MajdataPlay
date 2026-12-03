package net.majdata.majdataplay.androidcontroller;

import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Reads and writes flat JSON objects whose values are strings or numbers, such as the dashboard text catalog and the
 * dashboard layout document. It has no Android dependency so that plain-JDK tests can run it.
 */
final class FlatJson {
    private FlatJson() {
    }

    /**
     * Parses a flat JSON object. String values keep their unescaped text; number, boolean and null values are kept as
     * their literal text. Nested objects and arrays are rejected.
     *
     * @param json The JSON text.
     * @return The members in document order, or null when the text is not a flat JSON object.
     */
    static Map<String, String> parse(String json) {
        if (json == null) {
            return null;
        }
        Reader reader = new Reader(json);
        try {
            Map<String, String> result = reader.object();
            reader.skipWhitespace();
            if (!reader.atEnd()) {
                return null;
            }
            return result;
        }
        catch (IllegalArgumentException malformed) {
            return null;
        }
    }

    /**
     * Writes a flat JSON object with string values.
     *
     * @param members The members in the order to write; null values are written as JSON null.
     * @return The JSON text.
     */
    static String write(Map<String, String> members) {
        StringBuilder out = new StringBuilder("{");
        boolean first = true;
        for (Map.Entry<String, String> member : members.entrySet()) {
            if (!first) {
                out.append(',');
            }
            first = false;
            quote(out, member.getKey());
            out.append(':');
            if (member.getValue() == null) {
                out.append("null");
            }
            else {
                quote(out, member.getValue());
            }
        }
        return out.append('}').toString();
    }

    /**
     * Appends a JSON string literal.
     *
     * @param out The output.
     * @param value The string to quote.
     */
    private static void quote(StringBuilder out, String value) {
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

    /** A cursor over JSON text that throws {@link IllegalArgumentException} on malformed input. */
    private static final class Reader {
        /** The JSON text. */
        private final String text;
        /** The read position. */
        private int position;

        /**
         * Creates a reader.
         *
         * @param text The JSON text.
         */
        Reader(String text) {
            this.text = text;
        }

        /**
         * Returns whether every character was read.
         *
         * @return True at the end of the text.
         */
        boolean atEnd() {
            return position >= text.length();
        }

        /** Skips JSON whitespace. */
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
         * Reads one expected character after whitespace.
         *
         * @param expected The expected character.
         */
        private void expect(char expected) {
            skipWhitespace();
            if (atEnd() || text.charAt(position) != expected) {
                throw new IllegalArgumentException("Expected " + expected + " at " + position);
            }
            position++;
        }

        /**
         * Reads a flat object.
         *
         * @return The members in document order.
         */
        Map<String, String> object() {
            Map<String, String> result = new LinkedHashMap<>();
            expect('{');
            skipWhitespace();
            if (!atEnd() && text.charAt(position) == '}') {
                position++;
                return result;
            }
            while (true) {
                skipWhitespace();
                String key = string();
                expect(':');
                skipWhitespace();
                result.put(key, value());
                skipWhitespace();
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated object");
                }
                char c = text.charAt(position++);
                if (c == '}') {
                    return result;
                }
                if (c != ',') {
                    throw new IllegalArgumentException("Expected , or } at " + (position - 1));
                }
            }
        }

        /**
         * Reads a string, number, boolean or null value.
         *
         * @return The value text; null for JSON null.
         */
        private String value() {
            if (atEnd()) {
                throw new IllegalArgumentException("Missing value");
            }
            char c = text.charAt(position);
            if (c == '"') {
                return string();
            }
            if (c == '{' || c == '[') {
                throw new IllegalArgumentException("Nested values are not supported");
            }
            int start = position;
            while (!atEnd()) {
                char next = text.charAt(position);
                if (next == ',' || next == '}' || next == ' ' || next == '\t' || next == '\n' || next == '\r') {
                    break;
                }
                position++;
            }
            String literal = text.substring(start, position);
            if (literal.equals("null")) {
                return null;
            }
            if (literal.equals("true") || literal.equals("false") || literal.matches("-?\\d+(\\.\\d+)?([eE][+-]?\\d+)?")) {
                return literal;
            }
            throw new IllegalArgumentException("Invalid literal " + literal);
        }

        /**
         * Reads a string literal and resolves its escapes.
         *
         * @return The string.
         */
        private String string() {
            if (atEnd() || text.charAt(position) != '"') {
                throw new IllegalArgumentException("Expected string at " + position);
            }
            position++;
            StringBuilder out = new StringBuilder();
            while (true) {
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated string");
                }
                char c = text.charAt(position++);
                if (c == '"') {
                    return out.toString();
                }
                if (c < 0x20) {
                    throw new IllegalArgumentException("Control character in string");
                }
                if (c != '\\') {
                    out.append(c);
                    continue;
                }
                if (atEnd()) {
                    throw new IllegalArgumentException("Unterminated escape");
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
                            throw new IllegalArgumentException("Short unicode escape");
                        }
                        try {
                            out.append((char) Integer.parseInt(text.substring(position, position + 4), 16));
                        }
                        catch (NumberFormatException invalid) {
                            throw new IllegalArgumentException("Invalid unicode escape", invalid);
                        }
                        position += 4;
                        break;
                    default:
                        throw new IllegalArgumentException("Invalid escape " + escape);
                }
            }
        }
    }
}
