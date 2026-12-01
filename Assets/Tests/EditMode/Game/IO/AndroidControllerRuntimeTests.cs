#nullable enable
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MajdataPlay.i18n;
using MajdataPlay.IO.AndroidController;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace MajdataPlay.Tests.Game.IO
{
    /// <summary>
    /// Verifies the Android controller runtime pieces of the external display and phone dashboard: the OFF invariants,
    /// renderer availability, the override handshake of <see cref="ExternalDisplaySession"/>, the dashboard scene names,
    /// and the completeness of the dashboard text catalog in every bundled language.
    /// </summary>
    public class AndroidControllerRuntimeTests
    {
        /// <summary>The phone buffer width of the substitute display.</summary>
        private const int PhoneWidth = 1080;
        /// <summary>The phone buffer height of the substitute display.</summary>
        private const int PhoneHeight = 2400;

        /// <summary>Checks that the dormant runtime changes nothing: no layout override, no frame-rate routing, no session.</summary>
        [Test]
        public void Off_RuntimeIsDormant()
        {
            Assert.That(AndroidControllerRuntime.IsActive, Is.False);
            AndroidControllerRuntime.Initialize();
            AndroidControllerRuntime.OnPreUpdate();
            AndroidControllerRuntime.OnLateUpdate();
            Assert.That(AndroidControllerRuntime.IsActive, Is.False, "only the Android player starts the runtime");
            Assert.That(AndroidControllerRuntime.RoutesFrameRate(120), Is.False, "the stock phone refresh request stays");
            Assert.That(ExternalDisplayLayout.IsActive, Is.False);
            Assert.That(ExternalDisplayLayout.PhoneTransform(true), Is.True, "the saved phone transform applies");
            Assert.That(ExternalDisplayLayout.PhoneTransform(false), Is.False);
        }

        /// <summary>Checks the renderer gate that runs before Java may bind an external surface.</summary>
        [Test]
        public void Availability_RendererAndSecondaryDisplay()
        {
            Assert.That(ExternalDisplayAvailability.Resolve(GraphicsDeviceType.OpenGLES3, false),
                Is.EqualTo(ExternalDisplayAvailability.Available));
            Assert.That(ExternalDisplayAvailability.Resolve(GraphicsDeviceType.Vulkan, false),
                Is.EqualTo(ExternalDisplayAvailability.VulkanQualified
                    ? ExternalDisplayAvailability.Available : ExternalDisplayAvailability.VulkanUnavailable));
            Assert.That(ExternalDisplayAvailability.Resolve(GraphicsDeviceType.Null, false),
                Is.EqualTo(ExternalDisplayAvailability.BackendUnavailable));
            Assert.That(ExternalDisplayAvailability.Resolve(GraphicsDeviceType.OpenGLES3, true),
                Is.EqualTo(ExternalDisplayAvailability.SecondaryDisplayActive), "Unity's own secondary window wins");
        }

        /// <summary>Checks that a blocked renderer tells Java the reason without ever suspending phone scaling.</summary>
        [Test]
        public void DisplaySession_BlockedOutputNeverAcquiresOverride()
        {
            var calls = new List<string>();
            var session = new ExternalDisplaySession(new FakeBridge(calls), new FakeHost(calls), () => 0f);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.VulkanUnavailable);
            session.OnPreUpdate();
            Assert.That(calls, Is.EqualTo(new[] { "display True 90 60 1" }));
            Assert.That(session.HoldsDisplay, Is.False);
            Assert.That(session.OutputRequested, Is.False);
        }

        /// <summary>
        /// Checks the handshake: the override is acquired before Java may bind, stays held while output is requested even
        /// after the phone buffer settled, and is released with the validated phone size once output is switched off.
        /// </summary>
        [Test]
        public void DisplaySession_OverrideBeforeBindAndReleasedAfterPhoneSettles()
        {
            var calls = new List<string>();
            var now = 0f;
            var session = new ExternalDisplaySession(new FakeBridge(calls), new FakeHost(calls), () => now);
            session.Configure(true, 270, 120, ExternalDisplayAvailability.Available);
            Assert.That(calls, Is.EqualTo(new[] { "override True", "display True 270 120 0" }), "override first, then Java");

            var restored = 0;
            session.PhoneRestored += () => restored++;
            for (; now < 2f; now += .1f)
            {
                session.OnPreUpdate();
            }
            Assert.That(restored, Is.EqualTo(1), "the phone buffer settled");
            Assert.That(calls, Has.No.Member("override False 1080 2400"), "the override stays held while output is requested");
            Assert.That(session.HoldsDisplay, Is.True);

            session.Configure(false, 270, 120, ExternalDisplayAvailability.Available);
            Assert.That(calls[calls.Count - 2], Is.EqualTo("override False 1080 2400"), "released with the validated phone size");
            Assert.That(calls[calls.Count - 1], Is.EqualTo("display False 270 120 0"));
            Assert.That(session.HoldsDisplay, Is.False);

            var count = calls.Count;
            session.OnPreUpdate();
            Assert.That(calls.Count, Is.EqualTo(count), "an idle session makes no Java call");
        }

        /// <summary>Checks that stopping before the phone settled keeps following ownership until it did.</summary>
        [Test]
        public void DisplaySession_StopDrainsUntilPhoneSettles()
        {
            var calls = new List<string>();
            var now = 0f;
            var session = new ExternalDisplaySession(new FakeBridge(calls), new FakeHost(calls), () => now);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            session.Stop();
            Assert.That(session.HoldsDisplay, Is.True, "the phone buffer is not validated yet");
            for (; now < 2f && session.HoldsDisplay; now += .1f)
            {
                session.OnPreUpdate();
            }
            Assert.That(session.HoldsDisplay, Is.False);
            Assert.That(calls, Has.Member("override False 1080 2400"));
        }

        /// <summary>Checks that the dashboard receives the practice scene as <c>Practice</c> and every other scene by name.</summary>
        [Test]
        public void Stats_SceneNames()
        {
            Assert.That(DashboardStatsBridge.SceneName(MajScenes.Parctice), Is.EqualTo("Practice"));
            Assert.That(DashboardStatsBridge.SceneName(MajScenes.Title), Is.EqualTo("Title"));
            Assert.That(DashboardStatsBridge.SceneName(MajScenes.TotalResult), Is.EqualTo("TotalResult"));
        }

        /// <summary>Checks that the catalog sent to Java holds every key Java looks up.</summary>
        [Test]
        public void Text_CatalogHoldsEveryKey()
        {
            var json = JObject.Parse(DashboardTextSync.BuildCatalogJson(key => key + "!"));
            Assert.That(json.Count, Is.EqualTo(DashboardTextSync.Keys.Count));
            foreach (var (suffix, _) in DashboardTextSync.Keys)
            {
                var key = DashboardTextSync.KeyPrefix + suffix;
                Assert.That(json[key]!.Value<string>(), Is.EqualTo(key + "!"));
            }
        }

        /// <summary>
        /// Checks that every bundled language and the template translate every dashboard key, with exactly the placeholders
        /// Java fills in.
        /// </summary>
        /// <param name="code">The language code.</param>
        [TestCase("en-US")]
        [TestCase("ja-JP")]
        [TestCase("zh-CN")]
        [TestCase("zh-TW")]
        public void Text_TranslatedInEveryBundledLanguage(string code)
        {
            var translations = Localization.Parse(Resources.Load<TextAsset>("Langs/" + code).text)!.GetTranslations();
            var template = JArray.Parse(Resources.Load<TextAsset>("Langs/template.tpl").text).ToObject<string[]>()!;
            foreach (var (suffix, placeholders) in DashboardTextSync.Keys)
            {
                var key = DashboardTextSync.KeyPrefix + suffix;
                Assert.That(template, Does.Contain(key), key);
                Assert.That(translations.TryGetValue(key, out var text), Is.True, $"{code} {key}");
                var found = new SortedSet<int>();
                foreach (Match match in Regex.Matches(text!, @"\{(\d+)\}"))
                {
                    found.Add(int.Parse(match.Groups[1].Value));
                }
                var expected = new SortedSet<int>();
                for (var i = 0; i < placeholders; i++)
                {
                    expected.Add(i);
                }
                Assert.That(found, Is.EqualTo(expected), $"{code} {key} placeholders");
            }
        }

        /// <summary>Records the Java display calls.</summary>
        private sealed class FakeBridge : IAndroidDashboardBridge
        {
            /// <summary>The shared call log.</summary>
            private readonly List<string> _calls;

            /// <summary>Creates the bridge.</summary>
            /// <param name="calls">The shared call log.</param>
            public FakeBridge(List<string> calls)
            {
                _calls = calls;
            }

            /// <inheritdoc/>
            public void SetExternalDisplay(bool output, int rotationDegrees, int frameRate, int availability)
            {
                _calls.Add($"display {output} {rotationDegrees} {frameRate} {availability}");
            }

            /// <inheritdoc/>
            public long DisplaySession()
            {
                return 0;
            }

            /// <inheritdoc/>
            public long DisplayEpoch()
            {
                return 0;
            }

            /// <inheritdoc/>
            public void ReportRenderSize(long session, int width, int height)
            {
            }

            /// <inheritdoc/>
            public int[]? PhoneDisplaySize()
            {
                return new[] { PhoneWidth, PhoneHeight };
            }

            /// <inheritdoc/>
            public void SetStats(string statsJson)
            {
            }

            /// <inheritdoc/>
            public bool SetArtwork(int kind, byte[] png)
            {
                return true;
            }

            /// <inheritdoc/>
            public void SetDashboardText(string languageTag, string catalogJson)
            {
            }

            /// <inheritdoc/>
            public void SetDashboardLayout(string? layoutJson)
            {
            }

            /// <inheritdoc/>
            public string? TakeDashboardLayoutChange()
            {
                return null;
            }
        }

        /// <summary>A phone that already shows its native 1080x2400 buffer and records override changes.</summary>
        private sealed class FakeHost : IExternalDisplayHost
        {
            /// <summary>The shared call log.</summary>
            private readonly List<string> _calls;

            /// <summary>Creates the host.</summary>
            /// <param name="calls">The shared call log.</param>
            public FakeHost(List<string> calls)
            {
                _calls = calls;
            }

            /// <inheritdoc/>
            public int ScreenWidth => PhoneWidth;
            /// <inheritdoc/>
            public int ScreenHeight => PhoneHeight;
            /// <inheritdoc/>
            public int RenderingWidth => PhoneWidth;
            /// <inheritdoc/>
            public int RenderingHeight => PhoneHeight;

            /// <inheritdoc/>
            public void SetResolution(int width, int height)
            {
                _calls.Add($"resolution {width} {height}");
            }

            /// <inheritdoc/>
            public void SetExternalOverride(bool active, int validatedPhoneWidth = 0, int validatedPhoneHeight = 0)
            {
                _calls.Add(active ? "override True" : $"override False {validatedPhoneWidth} {validatedPhoneHeight}");
            }

            /// <inheritdoc/>
            public bool TryGetPhoneDisplaySize(out int width, out int height)
            {
                width = PhoneWidth;
                height = PhoneHeight;
                return true;
            }

            /// <inheritdoc/>
            public void ReportRenderSize(long session, int width, int height)
            {
            }

            /// <inheritdoc/>
            public void Log(string message)
            {
            }
        }
    }
}
