#nullable enable
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Reads the TextMeshPro tags of a text, which the controllers emit and which songs and players may contain.</summary>
    /// <remarks>
    /// Every converted label interprets rich text like its source. Tags without a counterpart in Godot, for example a
    /// link, are hidden as in Unity and leave the text unchanged. An unknown tag is ordinary text, as in TextMeshPro.
    /// </remarks>
    internal sealed class TextMarkup
    {
        /// <summary>Matches everything which has the form of a tag. TextMeshPro reads at most 128 characters.</summary>
        private static readonly Regex Tags = new(
            "<(?<name>[/a-z#][^<>=\\s]{0,127})(?:(?:=(?<value>[^<>]{0,127}))|\\s[^<>]{0,127})?>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Matches a number with the units of TextMeshPro.</summary>
        private static readonly Regex Numbers = new(
            "^(?<number>[+-]?[0-9]*\\.?[0-9]+)(?<unit>%|em|px|e|p)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>The colors which TextMeshPro accepts by name.</summary>
        private static readonly Dictionary<string, Color> Names = new(StringComparer.OrdinalIgnoreCase)
        {
            ["red"] = Color.Color8(255, 0, 0),
            ["lightblue"] = Color.Color8(173, 216, 230),
            ["blue"] = Color.Color8(0, 0, 255),
            ["grey"] = Color.Color8(128, 128, 128),
            ["black"] = Color.Color8(0, 0, 0),
            ["green"] = Color.Color8(0, 255, 0),
            ["white"] = Color.Color8(255, 255, 255),
            ["orange"] = Color.Color8(255, 128, 0),
            ["purple"] = Color.Color8(160, 32, 240),
            ["yellow"] = new Color(1f, 0.92156863f, 0.015686275f)
        };

        /// <summary>The known tags whose effect is not reproduced.</summary>
        private static readonly HashSet<string> Hidden = new(StringComparer.OrdinalIgnoreCase)
        {
            "/pos", "/noparse", "mark", "/mark", "font-weight", "/font-weight", "voffset", "/voffset", "page", "nobr",
            "/nobr", "/font", "/material", "/gradient", "/style", "space", "a", "/a", "link", "/link", "align", "/align",
            "width", "/width", "cspace", "/cspace", "class", "/class", "lowercase", "/lowercase", "allcaps", "/allcaps",
            "uppercase", "/uppercase", "smallcaps", "/smallcaps", "margin", "/margin", "margin-left", "margin-right",
            "indent", "/indent", "line-indent", "/line-indent", "line-height", "/line-height", "scale", "/scale",
            "rotate", "/rotate", "action", "/action"
        };

        /// <summary>Enclosing sizes, relative to the label and in pixels.</summary>
        private readonly Stack<(float Scale, float Growth)> _sizes = new();

        /// <summary>Enclosing colors with their opacity.</summary>
        private readonly Stack<(Color Tint, float Alpha)> _tints = new();

        /// <summary>The number of open tags of each font style.</summary>
        private readonly int[] _depths = new int[6];

        /// <summary>Visible text.</summary>
        private readonly StringBuilder _plain = new();

        /// <summary>Receives the visible runs.</summary>
        private readonly List<TextRun> _runs;

        /// <summary>Current style. An explicit position applies only to the first run.</summary>
        private TextRun _style = new();

        /// <summary>Whether the text follows a noparse tag.</summary>
        private bool _isLiteral;

        /// <summary>Starts reading one text.</summary>
        /// <param name="runs">Receives the visible runs.</param>
        private TextMarkup(List<TextRun> runs)
        {
            _runs = runs;
        }

        /// <summary>Splits a formatted text at its tags and line breaks.</summary>
        /// <param name="value">The text assigned by an original controller.</param>
        /// <param name="runs">Receives the visible runs, replacing its previous content.</param>
        /// <returns>The visible text, or null when the value contains no known tag.</returns>
        internal static string? Parse(string value, List<TextRun> runs)
        {
            runs.Clear();
            if (!value.Contains('<'))
            {
                return null;
            }
            return new TextMarkup(runs).Read(value);
        }

        /// <summary>Reads the whole text.</summary>
        /// <param name="value">The text assigned by an original controller.</param>
        /// <returns>The visible text, or null when the value contains no known tag.</returns>
        private string? Read(string value)
        {
            var start = 0;
            var isTagged = false;
            for (var tag = Tags.Match(value); tag.Success; tag = tag.NextMatch())
            {
                var name = tag.Groups["name"].Value.ToLowerInvariant();
                var isIgnored = _isLiteral && name != "/noparse";
                var previous = _style;
                if (isIgnored || !Apply(name, Unquote(tag.Groups["value"].Value)))
                {
                    continue;
                }
                var next = _style;
                _style = previous;
                AddText(value.Substring(start, tag.Index - start));
                // The segment before the tag has consumed the position and advanced the line.
                _style = next with { Line = _style.Line, Position = name == "pos" ? next.Position : _style.Position };
                start = tag.Index + tag.Length;
                isTagged = true;
                if (name == "br")
                {
                    AddText("\n");
                }
            }
            if (!isTagged)
            {
                return null;
            }
            AddText(value.Substring(start));
            return _plain.ToString();
        }

        /// <summary>Appends the lines of one segment without tags.</summary>
        /// <param name="text">Characters between two tags.</param>
        private void AddText(string text)
        {
            _plain.Append(text);
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    _style = _style with { Line = _style.Line + 1, Position = null };
                }
                if (lines[i].Length > 0)
                {
                    _runs.Add(_style with { Text = lines[i] });
                    _style = _style with { Position = null };
                }
            }
        }

        /// <summary>Applies one tag to the following characters.</summary>
        /// <param name="name">The lower-case name, including the slash of a closing tag.</param>
        /// <param name="value">The value without quotes.</param>
        /// <returns>False when TextMeshPro would show the tag as text.</returns>
        private bool Apply(string name, string value)
        {
            if (name[0] == '#')
            {
                return SetColor(name);
            }
            switch (name)
            {
                case "b" or "/b":
                    return SetStyle(TextRunStyle.Bold, name[0] != '/');
                case "i" or "/i":
                    return SetStyle(TextRunStyle.Italic, name[0] != '/');
                case "u" or "/u":
                    return SetStyle(TextRunStyle.Underline, name[0] != '/');
                case "s" or "/s":
                    return SetStyle(TextRunStyle.Strikethrough, name[0] != '/');
                case "sup" or "/sup":
                    return SetStyle(TextRunStyle.Superscript, name[0] != '/');
                case "sub" or "/sub":
                    return SetStyle(TextRunStyle.Subscript, name[0] != '/');
                case "color":
                    return SetColor(value);
                case "/color":
                    _tints.TryPop(out _);
                    var hasColor = _tints.TryPeek(out var outer);
                    _style = _style with { Tint = hasColor ? outer.Tint : null, Alpha = hasColor ? outer.Alpha : 1f };
                    return true;
                case "alpha":
                    return SetAlpha(value);
                case "size":
                    return SetSize(value);
                case "/size":
                    _sizes.TryPop(out _);
                    var enclosing = _sizes.TryPeek(out var size) ? size : (1f, 0f);
                    _style = _style with { Scale = enclosing.Item1, Growth = enclosing.Item2 };
                    return true;
                case "pos":
                    return SetPosition(value);
                case "mspace":
                    return SetCell(value);
                case "/mspace":
                    _style = _style with { Cell = 0f };
                    return true;
                case "noparse":
                    _isLiteral = true;
                    return true;
                case "br":
                    return true;
                case "font" or "material":
                    // Other assets are resolved by name and the game has none for a text to choose.
                    return value.Equals("default", StringComparison.OrdinalIgnoreCase);
                default:
                    _isLiteral &= name != "/noparse";
                    return Hidden.Contains(name);
            }
        }

        /// <summary>Opens or closes a font style, which ends with its outermost tag.</summary>
        /// <param name="style">The style of the tag.</param>
        /// <param name="isOpening">Whether the tag starts the style.</param>
        /// <returns>Always true, because these tags have no value.</returns>
        private bool SetStyle(TextRunStyle style, bool isOpening)
        {
            ref var depth = ref _depths[BitOperations.TrailingZeroCount((int)style)];
            depth = isOpening ? depth + 1 : Math.Max(0, depth - 1);
            var others = _style.Style & ~style;
            _style = _style with { Style = depth > 0 ? others | style : others };
            return true;
        }

        /// <summary>Starts a color given by its digits or by its name.</summary>
        /// <param name="value">Three, four, six or eight digits after a number sign, or a name.</param>
        /// <returns>Whether TextMeshPro knows the color.</returns>
        private bool SetColor(string value)
        {
            Color tint;
            if (value.StartsWith('#') && Color.HtmlIsValid(value))
            {
                tint = Color.FromHtml(value);
            }
            else if (!Names.TryGetValue(value, out tint))
            {
                return false;
            }
            var opaque = new Color(tint, 1f);
            _tints.Push((opaque, tint.A));
            _style = _style with { Tint = opaque, Alpha = tint.A };
            return true;
        }

        /// <summary>Changes the opacity until the next color.</summary>
        /// <param name="value">Two hexadecimal digits after a number sign.</param>
        /// <returns>Whether the value has the expected form.</returns>
        private bool SetAlpha(string value)
        {
            if (value.Length != 3 || !byte.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var alpha))
            {
                return false;
            }
            _style = _style with { Alpha = alpha / 255f };
            return true;
        }

        /// <summary>Starts a font size, which is relative to the label or absolute.</summary>
        /// <param name="value">A number with an optional unit. A signed number of pixels is added to the size of the label.</param>
        /// <returns>Whether the value is a number.</returns>
        private bool SetSize(string value)
        {
            if (!TryReadNumber(value, out var number, out var unit))
            {
                return false;
            }
            var isRelative = value[0] is '+' or '-';
            var size = unit switch
            {
                '%' => (number / 100f, 0f),
                'e' => (number, 0f),
                _ => (isRelative ? 1f : 0f, number)
            };
            _sizes.Push(size);
            _style = _style with { Scale = size.Item1, Growth = size.Item2 };
            return true;
        }

        /// <summary>Moves the following characters to a fraction of the text rectangle.</summary>
        /// <param name="value">A percentage. Other units are read and ignored.</param>
        /// <returns>Whether the value is a number.</returns>
        private bool SetPosition(string value)
        {
            if (!TryReadNumber(value, out var number, out var unit))
            {
                return false;
            }
            if (unit == '%')
            {
                _style = _style with { Position = number / 100f };
            }
            return true;
        }

        /// <summary>Gives the following characters the same advance.</summary>
        /// <param name="value">A number of font sizes. Other units are read and ignored.</param>
        /// <returns>Whether the value is a number.</returns>
        private bool SetCell(string value)
        {
            if (!TryReadNumber(value, out var number, out var unit))
            {
                return false;
            }
            if (unit == 'e')
            {
                _style = _style with { Cell = number };
            }
            return true;
        }

        /// <summary>Gets the value of a tag without quotes and further attributes.</summary>
        /// <param name="value">Everything after the equals sign.</param>
        /// <returns>The first value.</returns>
        private static string Unquote(string value)
        {
            var isQuoted = value.StartsWith('"');
            var end = isQuoted ? value.IndexOf('"', 1) : value.IndexOf(' ');
            var start = isQuoted ? 1 : 0;
            return end < 0 ? value.Substring(start) : value.Substring(start, end - start);
        }

        /// <summary>Reads a number and its unit.</summary>
        /// <param name="value">The value of a tag.</param>
        /// <param name="number">Receives the number.</param>
        /// <param name="unit">Receives the first letter of the unit, where p stands for pixels.</param>
        /// <returns>Whether the value is a number.</returns>
        private static bool TryReadNumber(string value, out float number, out char unit)
        {
            var match = Numbers.Match(value);
            number = 0f;
            unit = 'p';
            if (!match.Success)
            {
                return false;
            }
            var suffix = match.Groups["unit"].Value;
            unit = suffix.Length > 0 ? char.ToLowerInvariant(suffix[0]) : unit;
            return float.TryParse(match.Groups["number"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }
    }
}
