#nullable enable
using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Reads the TextMeshPro tags which the original controllers emit.</summary>
    internal static class TextMarkup
    {
        /// <summary>Matches the emitted tags. Any other angle bracket is ordinary text, as in TextMeshPro.</summary>
        private static readonly Regex Tags = new(
            "<(?:(?<name>color)=#(?<value>[0-9a-f]{6})|(?<name>size|pos)=(?<value>[0-9.]+)%|" +
            "(?<name>mspace)=(?<value>[0-9.]+)em|(?<name>sup)|/(?<end>color|size|mspace|sup))>",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Splits a formatted text at its tags and line breaks.</summary>
        /// <param name="value">The text assigned by an original controller.</param>
        /// <param name="runs">Receives the visible runs, replacing its previous content.</param>
        /// <returns>The visible text, or null when the value contains no supported tag.</returns>
        internal static string? Parse(string value, List<TextRun> runs)
        {
            runs.Clear();
            if (!value.Contains('<'))
            {
                return null;
            }
            var tag = Tags.Match(value);
            if (!tag.Success)
            {
                return null;
            }

            var plain = new StringBuilder(value.Length);
            var sizes = new Stack<float>();
            var tints = new Stack<Color>();
            var style = new TextRun(string.Empty, 0, 1f, false, null, null, 0f);
            var start = 0;
            while (true)
            {
                var end = tag.Success ? tag.Index : value.Length;
                AddRuns(value.Substring(start, end - start), ref style, runs);
                plain.Append(value, start, end - start);
                if (!tag.Success)
                {
                    return plain.ToString();
                }
                start = end + tag.Length;
                style = Apply(tag, style, sizes, tints);
                tag = tag.NextMatch();
            }
        }

        /// <summary>Appends the lines of one untagged segment.</summary>
        /// <param name="text">Characters between two tags.</param>
        /// <param name="style">Current style. An explicit position applies only to the first run.</param>
        /// <param name="runs">Receives the runs.</param>
        private static void AddRuns(string text, ref TextRun style, List<TextRun> runs)
        {
            var lines = text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (i > 0)
                {
                    style = style with { Line = style.Line + 1, Position = null };
                }
                if (lines[i].Length > 0)
                {
                    runs.Add(style with { Text = lines[i] });
                    style = style with { Position = null };
                }
            }
        }

        /// <summary>Applies one opening or closing tag to the following characters.</summary>
        /// <param name="tag">A match of the supported tags.</param>
        /// <param name="style">Style before the tag.</param>
        /// <param name="sizes">Enclosing sizes.</param>
        /// <param name="tints">Enclosing colors.</param>
        /// <returns>Style after the tag.</returns>
        private static TextRun Apply(Match tag, TextRun style, Stack<float> sizes, Stack<Color> tints)
        {
            var value = tag.Groups["value"].Value;
            switch (tag.Groups["name"].Value.ToLowerInvariant())
            {
                case "color":
                    var tint = Color.FromHtml(value);
                    tints.Push(tint);
                    return style with { Tint = tint };
                case "size":
                    var scale = ParseNumber(value) / 100f;
                    sizes.Push(scale);
                    return style with { Scale = scale };
                case "pos":
                    return style with { Position = ParseNumber(value) / 100f };
                case "mspace":
                    return style with { Cell = ParseNumber(value) };
                case "sup":
                    return style with { Raised = true };
            }

            switch (tag.Groups["end"].Value.ToLowerInvariant())
            {
                case "color":
                    tints.TryPop(out _);
                    return style with { Tint = tints.TryPeek(out var outer) ? outer : null };
                case "size":
                    sizes.TryPop(out _);
                    return style with { Scale = sizes.TryPeek(out var enclosing) ? enclosing : 1f };
                case "mspace":
                    return style with { Cell = 0f };
                default:
                    return style with { Raised = false };
            }
        }

        /// <summary>Reads the numeric part of a tag.</summary>
        /// <param name="value">Digits and an optional decimal point.</param>
        /// <returns>The parsed number, or zero for a malformed one.</returns>
        private static float ParseNumber(string value)
        {
            return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : 0f;
        }
    }
}
