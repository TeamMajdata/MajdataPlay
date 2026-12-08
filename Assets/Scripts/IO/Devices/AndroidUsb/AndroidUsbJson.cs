#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace MajdataPlay.IO
{
    /// <summary>
    /// A minimal JSON reader and writer for the infrequent Android USB configuration documents: candidate rules,
    /// descriptor snapshots and open plans. It has no Unity or package dependency, so the standalone validation harness
    /// runs it directly. Objects parse to <see cref="Dictionary{TKey, TValue}"/>, arrays to <see cref="List{T}"/>,
    /// integers to <see cref="long"/>, other numbers to <see cref="double"/>, and strings, booleans and null as such.
    /// </summary>
    internal static class AndroidUsbJson
    {
        /// <summary>The deepest nesting accepted by <see cref="Parse"/>.</summary>
        private const int MaxDepth = 32;

        /// <summary>Parses one JSON document.</summary>
        /// <param name="json">The document.</param>
        /// <returns>The root value.</returns>
        /// <exception cref="FormatException">The document is not valid JSON or nests too deeply.</exception>
        internal static object? Parse(string json)
        {
            if (json is null)
            {
                throw new FormatException("The JSON document is missing.");
            }
            var position = 0;
            var value = ParseValue(json, ref position, 0);
            SkipWhitespace(json, ref position);
            if (position != json.Length)
            {
                throw new FormatException($"Unexpected JSON content at {position}.");
            }
            return value;
        }

        /// <summary>Returns a property of an object.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <returns>The property value, or null when absent or null.</returns>
        /// <exception cref="FormatException"><paramref name="value"/> is not an object.</exception>
        internal static object? Property(object? value, string name)
        {
            if (value is not Dictionary<string, object?> map)
            {
                throw new FormatException($"Expected a JSON object holding '{name}'.");
            }
            return map.TryGetValue(name, out var property) ? property : null;
        }

        /// <summary>Returns a required integer property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <returns>The integer.</returns>
        /// <exception cref="FormatException">The property is missing or not an integer.</exception>
        internal static long Integer(object? value, string name)
        {
            if (Property(value, name) is long number)
            {
                return number;
            }
            throw new FormatException($"Expected the integer property '{name}'.");
        }

        /// <summary>Returns an optional integer property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <param name="fallback">The value of an absent or null property.</param>
        /// <returns>The integer, or <paramref name="fallback"/>.</returns>
        /// <exception cref="FormatException">The property is present but not an integer.</exception>
        internal static long Integer(object? value, string name, long fallback)
        {
            var property = Property(value, name);
            if (property is null)
            {
                return fallback;
            }
            if (property is long number)
            {
                return number;
            }
            throw new FormatException($"Expected the integer property '{name}'.");
        }

        /// <summary>Returns a required 32-bit integer property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <returns>The integer.</returns>
        /// <exception cref="FormatException">The property is missing, not an integer or out of range.</exception>
        internal static int Int32(object? value, string name)
        {
            var number = Integer(value, name);
            if (number < int.MinValue || number > int.MaxValue)
            {
                throw new FormatException($"The property '{name}' is out of range.");
            }
            return (int)number;
        }

        /// <summary>Returns an optional 32-bit integer property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <param name="fallback">The value of an absent or null property.</param>
        /// <returns>The integer, or <paramref name="fallback"/>.</returns>
        /// <exception cref="FormatException">The property is present but not an integer, or out of range.</exception>
        internal static int Int32(object? value, string name, int fallback)
        {
            var number = Integer(value, name, fallback);
            if (number < int.MinValue || number > int.MaxValue)
            {
                throw new FormatException($"The property '{name}' is out of range.");
            }
            return (int)number;
        }

        /// <summary>Returns an optional boolean property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <param name="fallback">The value of an absent or null property.</param>
        /// <returns>The boolean, or <paramref name="fallback"/>.</returns>
        /// <exception cref="FormatException">The property is present but not a boolean.</exception>
        internal static bool Boolean(object? value, string name, bool fallback)
        {
            var property = Property(value, name);
            if (property is null)
            {
                return fallback;
            }
            if (property is bool flag)
            {
                return flag;
            }
            throw new FormatException($"Expected the boolean property '{name}'.");
        }

        /// <summary>Returns an optional string property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <returns>The string, or null when absent or null.</returns>
        /// <exception cref="FormatException">The property is present but not a string.</exception>
        internal static string? String(object? value, string name)
        {
            var property = Property(value, name);
            if (property is null || property is string)
            {
                return (string?)property;
            }
            throw new FormatException($"Expected the string property '{name}'.");
        }

        /// <summary>Returns an optional array property.</summary>
        /// <param name="value">The object.</param>
        /// <param name="name">The property name.</param>
        /// <returns>The array, empty when absent or null.</returns>
        /// <exception cref="FormatException">The property is present but not an array.</exception>
        internal static IReadOnlyList<object?> Array(object? value, string name)
        {
            var property = Property(value, name);
            if (property is null)
            {
                return System.Array.Empty<object?>();
            }
            if (property is List<object?> list)
            {
                return list;
            }
            throw new FormatException($"Expected the array property '{name}'.");
        }

        /// <summary>Appends a JSON string literal.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="value">The string, or null for the null literal.</param>
        internal static void WriteString(StringBuilder builder, string? value)
        {
            if (value is null)
            {
                builder.Append("null");
                return;
            }
            builder.Append('"');
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"':
                        builder.Append("\\\"");
                        break;
                    case '\\':
                        builder.Append("\\\\");
                        break;
                    case '\n':
                        builder.Append("\\n");
                        break;
                    case '\r':
                        builder.Append("\\r");
                        break;
                    case '\t':
                        builder.Append("\\t");
                        break;
                    default:
                        if (character < 0x20)
                        {
                            builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        }
                        else
                        {
                            builder.Append(character);
                        }
                        break;
                }
            }
            builder.Append('"');
        }

        /// <summary>Appends a property name and its separator after an optional comma.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The property name.</param>
        /// <param name="first">Whether this is the first property of its object.</param>
        internal static void WriteName(StringBuilder builder, string name, bool first)
        {
            if (!first)
            {
                builder.Append(',');
            }
            WriteString(builder, name);
            builder.Append(':');
        }

        /// <summary>Appends an integer property.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The property name.</param>
        /// <param name="value">The value.</param>
        /// <param name="first">Whether this is the first property of its object.</param>
        internal static void WriteProperty(StringBuilder builder, string name, long value, bool first = false)
        {
            WriteName(builder, name, first);
            builder.Append(value.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>Appends a boolean property.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The property name.</param>
        /// <param name="value">The value.</param>
        /// <param name="first">Whether this is the first property of its object.</param>
        internal static void WriteProperty(StringBuilder builder, string name, bool value, bool first = false)
        {
            WriteName(builder, name, first);
            builder.Append(value ? "true" : "false");
        }

        /// <summary>Appends a string property.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The property name.</param>
        /// <param name="value">The value, or null.</param>
        /// <param name="first">Whether this is the first property of its object.</param>
        internal static void WriteProperty(StringBuilder builder, string name, string? value, bool first = false)
        {
            WriteName(builder, name, first);
            WriteString(builder, value);
        }

        /// <summary>Appends a byte array property as an array of unsigned integers.</summary>
        /// <param name="builder">The output.</param>
        /// <param name="name">The property name.</param>
        /// <param name="value">The bytes.</param>
        /// <param name="first">Whether this is the first property of its object.</param>
        internal static void WriteBytes(StringBuilder builder, string name, ReadOnlySpan<byte> value, bool first = false)
        {
            WriteName(builder, name, first);
            builder.Append('[');
            for (var i = 0; i < value.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(',');
                }
                builder.Append(value[i].ToString(CultureInfo.InvariantCulture));
            }
            builder.Append(']');
        }

        /// <summary>Parses one value.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position; advanced past the value.</param>
        /// <param name="depth">The nesting depth.</param>
        /// <returns>The value.</returns>
        /// <exception cref="FormatException">The value is malformed.</exception>
        private static object? ParseValue(string json, ref int position, int depth)
        {
            if (depth > MaxDepth)
            {
                throw new FormatException("The JSON document nests too deeply.");
            }
            SkipWhitespace(json, ref position);
            if (position >= json.Length)
            {
                throw new FormatException("Unexpected end of the JSON document.");
            }
            switch (json[position])
            {
                case '{':
                    return ParseObject(json, ref position, depth);
                case '[':
                    return ParseArray(json, ref position, depth);
                case '"':
                    return ParseString(json, ref position);
                case 't':
                    Expect(json, ref position, "true");
                    return true;
                case 'f':
                    Expect(json, ref position, "false");
                    return false;
                case 'n':
                    Expect(json, ref position, "null");
                    return null;
                default:
                    return ParseNumber(json, ref position);
            }
        }

        /// <summary>Parses one object.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position at the opening brace; advanced past the object.</param>
        /// <param name="depth">The nesting depth.</param>
        /// <returns>The properties.</returns>
        /// <exception cref="FormatException">The object is malformed or repeats a property.</exception>
        private static Dictionary<string, object?> ParseObject(string json, ref int position, int depth)
        {
            var result = new Dictionary<string, object?>(StringComparer.Ordinal);
            position++;
            SkipWhitespace(json, ref position);
            if (position < json.Length && json[position] == '}')
            {
                position++;
                return result;
            }
            while (true)
            {
                SkipWhitespace(json, ref position);
                if (position >= json.Length || json[position] != '"')
                {
                    throw new FormatException($"Expected a JSON property name at {position}.");
                }
                var name = ParseString(json, ref position);
                SkipWhitespace(json, ref position);
                if (position >= json.Length || json[position] != ':')
                {
                    throw new FormatException($"Expected ':' at {position}.");
                }
                position++;
                if (result.ContainsKey(name))
                {
                    throw new FormatException($"The JSON property '{name}' is repeated.");
                }
                result.Add(name, ParseValue(json, ref position, depth + 1));
                SkipWhitespace(json, ref position);
                if (position < json.Length && json[position] == ',')
                {
                    position++;
                    continue;
                }
                if (position < json.Length && json[position] == '}')
                {
                    position++;
                    return result;
                }
                throw new FormatException($"Expected ',' or '}}' at {position}.");
            }
        }

        /// <summary>Parses one array.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position at the opening bracket; advanced past the array.</param>
        /// <param name="depth">The nesting depth.</param>
        /// <returns>The elements.</returns>
        /// <exception cref="FormatException">The array is malformed.</exception>
        private static List<object?> ParseArray(string json, ref int position, int depth)
        {
            var result = new List<object?>();
            position++;
            SkipWhitespace(json, ref position);
            if (position < json.Length && json[position] == ']')
            {
                position++;
                return result;
            }
            while (true)
            {
                result.Add(ParseValue(json, ref position, depth + 1));
                SkipWhitespace(json, ref position);
                if (position < json.Length && json[position] == ',')
                {
                    position++;
                    continue;
                }
                if (position < json.Length && json[position] == ']')
                {
                    position++;
                    return result;
                }
                throw new FormatException($"Expected ',' or ']' at {position}.");
            }
        }

        /// <summary>Parses one string literal.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position at the opening quote; advanced past the closing quote.</param>
        /// <returns>The string.</returns>
        /// <exception cref="FormatException">The string is malformed.</exception>
        private static string ParseString(string json, ref int position)
        {
            var builder = new StringBuilder();
            position++;
            while (position < json.Length)
            {
                var character = json[position++];
                if (character == '"')
                {
                    return builder.ToString();
                }
                if (character != '\\')
                {
                    if (character < 0x20)
                    {
                        throw new FormatException($"Unescaped control character in a JSON string at {position - 1}.");
                    }
                    builder.Append(character);
                    continue;
                }
                if (position >= json.Length)
                {
                    break;
                }
                var escape = json[position++];
                switch (escape)
                {
                    case '"':
                    case '\\':
                    case '/':
                        builder.Append(escape);
                        break;
                    case 'b':
                        builder.Append('\b');
                        break;
                    case 'f':
                        builder.Append('\f');
                        break;
                    case 'n':
                        builder.Append('\n');
                        break;
                    case 'r':
                        builder.Append('\r');
                        break;
                    case 't':
                        builder.Append('\t');
                        break;
                    case 'u':
                        if (position + 4 > json.Length
                            || !int.TryParse(json.Substring(position, 4), NumberStyles.AllowHexSpecifier,
                                CultureInfo.InvariantCulture, out var code))
                        {
                            throw new FormatException($"Invalid JSON unicode escape at {position}.");
                        }
                        builder.Append((char)code);
                        position += 4;
                        break;
                    default:
                        throw new FormatException($"Invalid JSON escape at {position - 1}.");
                }
            }
            throw new FormatException("Unterminated JSON string.");
        }

        /// <summary>Parses one number.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position; advanced past the number.</param>
        /// <returns>A <see cref="long"/> for an integer, otherwise a <see cref="double"/>.</returns>
        /// <exception cref="FormatException">The number is malformed.</exception>
        private static object ParseNumber(string json, ref int position)
        {
            var start = position;
            var integral = true;
            while (position < json.Length)
            {
                var character = json[position];
                if ((character >= '0' && character <= '9') || character == '-' || character == '+')
                {
                    position++;
                    continue;
                }
                if (character == '.' || character == 'e' || character == 'E')
                {
                    integral = false;
                    position++;
                    continue;
                }
                break;
            }
            var text = json.Substring(start, position - start);
            if (integral && long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
            {
                return number;
            }
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
            {
                return real;
            }
            throw new FormatException($"Invalid JSON value at {start}.");
        }

        /// <summary>Consumes a literal.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position; advanced past the literal.</param>
        /// <param name="literal">The expected literal.</param>
        /// <exception cref="FormatException">The literal does not follow.</exception>
        private static void Expect(string json, ref int position, string literal)
        {
            if (string.CompareOrdinal(json, position, literal, 0, literal.Length) != 0)
            {
                throw new FormatException($"Invalid JSON value at {position}.");
            }
            position += literal.Length;
        }

        /// <summary>Skips JSON whitespace.</summary>
        /// <param name="json">The document.</param>
        /// <param name="position">The read position; advanced past the whitespace.</param>
        private static void SkipWhitespace(string json, ref int position)
        {
            while (position < json.Length)
            {
                var character = json[position];
                if (character != ' ' && character != '\t' && character != '\n' && character != '\r')
                {
                    return;
                }
                position++;
            }
        }
    }
}
