#nullable enable
using System;
using System.Collections.Generic;
using MajdataPlay.Diagnostics;
using MajdataPlay.i18n;
using Newtonsoft.Json;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Delivers the localized phone dashboard and status text to Java. The complete resolved catalog of the current
    /// language is sent when the feature starts and after every language change; Java keeps the latest catalog for the
    /// process and replays it to a recreated Activity, and a failed delivery is retried with backoff.
    /// </summary>
    internal sealed class DashboardTextSync : IDisposable
    {
        /// <summary>The prefix of every dashboard key.</summary>
        public const string KeyPrefix = "MAJTEXT_ANDROID_CONTROLLER_";

        /// <summary>
        /// The key suffixes Java looks up, with the number of <c>{n}</c> placeholders each one takes. The placeholder
        /// orders are part of the Java contract:
        /// <list type="bullet">
        /// <item><c>A11Y_WIDGET_POSITION</c>: widget title, width in cells, height in cells.</item>
        /// <item><c>A11Y_SONG</c>: title, artist, level.</item>
        /// <item><c>A11Y_SCORE</c>: achievement, combo, remaining DX score.</item>
        /// <item><c>A11Y_TIMING</c>: fast count, late count.</item>
        /// <item><c>A11Y_JUDGMENTS</c>: critical perfect, perfect, great, good, miss counts.</item>
        /// <item><c>A11Y_GRAPH</c>: elapsed and total time.</item>
        /// <item><c>A11Y_CONNECTION</c>: controller status, LED state, display status.</item>
        /// <item><c>A11Y_CLOCK</c>: local date, local time.</item>
        /// <item><c>A11Y_SENSORS</c>: touched sensors, pressed ring buttons, P1 state.</item>
        /// </list>
        /// </summary>
        public static readonly IReadOnlyList<(string Suffix, int Placeholders)> Keys = new (string, int)[]
        {
            ("WIDGET_SONG", 0), ("WIDGET_SONG_DESC", 0), ("WIDGET_SCORE", 0), ("WIDGET_SCORE_DESC", 0),
            ("WIDGET_JUDGMENTS", 0), ("WIDGET_JUDGMENTS_DESC", 0), ("WIDGET_TIMING", 0), ("WIDGET_TIMING_DESC", 0),
            ("WIDGET_GRAPH", 0), ("WIDGET_GRAPH_DESC", 0), ("WIDGET_SENSORS", 0), ("WIDGET_SENSORS_DESC", 0),
            ("WIDGET_CONNECTION", 0), ("WIDGET_CONNECTION_DESC", 0), ("WIDGET_CLOCK", 0), ("WIDGET_CLOCK_DESC", 0),
            ("DASHBOARD", 0), ("EDIT_DASHBOARD", 0), ("EDIT", 0), ("SAVE", 0), ("CANCEL", 0), ("SWITCH_TO_PHONE", 0),
            ("SWITCH_TO_EXTERNAL", 0),
            ("ADD_WIDGET", 0), ("ARRANGE", 0), ("EDIT_HINT", 0), ("VIEW_HINT", 0), ("EMPTY_HINT", 0), ("SAVED", 0),
            ("FINISH_EDITING", 0), ("SAVE_AND_FINISH", 0), ("DISCARD", 0), ("CONTINUE_EDITING", 0), ("PACK_GRID", 0),
            ("ALL_SMALL", 0), ("DEFAULT_LAYOUT", 0), ("PLAY_LAYOUT", 0), ("INPUT_LAYOUT", 0), ("CLEAR_LAYOUT", 0),
            ("RESIZE", 0), ("MOVE_FORWARD", 0), ("MOVE_BACKWARD", 0), ("DUPLICATE", 0), ("DELETE", 0),
            ("SIZE_SQUARE", 0), ("SIZE_WIDE", 0), ("SIZE_LARGE", 0), ("LIMIT_REACHED", 0), ("NO_SPACE", 0),
            ("MOVE_LIMIT", 0), ("DROP_HINT", 0), ("A11Y_EDIT", 0), ("A11Y_SAVE", 0), ("A11Y_WIDGET_POSITION", 3),
            ("LEVEL", 0), ("ACHIEVEMENT", 0), ("COMBO", 0), ("REMAINING_DX", 0), ("CRITICAL", 0), ("PERFECT", 0),
            ("GREAT", 0), ("GOOD", 0), ("MISS", 0), ("TOTAL", 0), ("FAST", 0), ("LATE", 0), ("NO_GRAPH", 0),
            ("TOUCH", 0), ("BUTTONS", 0), ("P1", 0), ("LED", 0), ("DISPLAY", 0), ("ON", 0), ("OFF", 0), ("READY", 0),
            ("PLAYING", 0), ("WAITING_FOR_GAME", 0), ("WAITING_FOR_STATS", 0), ("SCENE_TITLE", 0), ("SCENE_LIST", 0),
            ("SCENE_SORT_FIND", 0), ("SCENE_SETTING", 0), ("SCENE_RESULT", 0), ("SCENE_LOGIN", 0),
            ("SCENE_PRACTICE", 0), ("SCENE_OTHER", 0), ("A11Y_SONG", 3), ("A11Y_SCORE", 3), ("A11Y_JUDGMENTS", 5),
            ("A11Y_TIMING", 2), ("A11Y_GRAPH", 1), ("A11Y_SENSORS", 3), ("A11Y_CONNECTION", 3), ("A11Y_CLOCK", 2),
            ("WAITING_FOR_CONTROLLER", 0), ("PERMISSION_REQUIRED", 0), ("PERMISSION_DENIED", 0),
            ("UNSUPPORTED_DEVICE", 0), ("AMBIGUOUS_DEVICE", 0), ("CONNECTING", 0), ("CONNECTED", 0),
            ("DISCONNECTED", 0), ("RETRYING", 0), ("RELEASE_INPUTS", 0), ("INPUT_ERROR", 0), ("LED_ERROR", 0),
            ("WAITING_FOR_DISPLAY", 0), ("DISPLAY_ACTIVE", 0), ("DISPLAY_BUSY", 0), ("DISPLAY_ROUTE_FAILED", 0),
            ("DISPLAY_VULKAN_UNAVAILABLE", 0), ("DISPLAY_BACKEND_UNAVAILABLE", 0)
        };

        /// <summary>The Java session.</summary>
        private readonly IAndroidDashboardBridge _bridge;
        /// <summary>Returns the current unscaled time in seconds.</summary>
        private readonly Func<float> _clock;
        /// <summary>The backoff of the text delivery.</summary>
        private readonly AndroidControllerRetry _retry = new(1f, 30f);
        /// <summary>Whether the current language still has to reach Java.</summary>
        private bool _pending = true;

        /// <summary>Creates the synchronizer and follows language changes until <see cref="Dispose"/>.</summary>
        /// <param name="bridge">The Java session.</param>
        /// <param name="clock">Returns the current unscaled time in seconds.</param>
        public DashboardTextSync(IAndroidDashboardBridge bridge, Func<float> clock)
        {
            _bridge = bridge;
            _clock = clock;
            Localization.OnLanguageChanged += OnLanguageChanged;
        }

        /// <summary>Builds the complete catalog of resolved dashboard strings.</summary>
        /// <param name="resolve">Resolves a full localization key to its text.</param>
        /// <returns>A JSON object mapping every full key of <see cref="Keys"/> to its text.</returns>
        public static string BuildCatalogJson(Func<string, string> resolve)
        {
            var catalog = new Dictionary<string, string>(Keys.Count);
            foreach (var (suffix, _) in Keys)
            {
                var key = KeyPrefix + suffix;
                catalog[key] = resolve(key);
            }
            return JsonConvert.SerializeObject(catalog);
        }

        /// <summary>Delivers the current language when it changed or a previous delivery failed.</summary>
        public void Flush()
        {
            var now = _clock();
            if (!_pending || !_retry.IsReady(now))
            {
                return;
            }
            try
            {
                var language = Localization.Current;
                var json = BuildCatalogJson(key =>
                {
                    Localization.TryGetLocalizedText(key, out var text);
                    return text;
                });
                _bridge.SetDashboardText(language.Code, json);
                _pending = false;
                if (_retry.Succeed())
                {
                    MajDebug.LogInfo(nameof(DashboardTextSync), "Dashboard text delivery recovered");
                }
            }
            catch (Exception e)
            {
                var delay = _retry.Fail(now);
                MajDebug.LogWarning(nameof(DashboardTextSync), $"Dashboard text delivery failed, retry in {delay:0.#}s: {e.Message}");
            }
        }

        /// <summary>Stops following language changes.</summary>
        public void Dispose()
        {
            Localization.OnLanguageChanged -= OnLanguageChanged;
        }

        /// <summary>Marks the new language for delivery and sends it at once.</summary>
        /// <param name="sender">The event sender.</param>
        /// <param name="language">The new current language.</param>
        private void OnLanguageChanged(object? sender, Language language)
        {
            _pending = true;
            Flush();
        }
    }
}
