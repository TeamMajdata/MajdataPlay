#nullable enable
using System;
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
    /// renderer availability, the per-route override handshake of <see cref="ExternalDisplaySession"/>, the dashboard
    /// statistics gate and scene names,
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
            Assert.That(AndroidControllerRuntime.HasSecondaryDisplayCamera(
                new[] { true, true }, new[] { 0, 0 }), Is.False,
                "an auto-detected presentation display with no secondary camera must not block external output");
            Assert.That(AndroidControllerRuntime.HasSecondaryDisplayCamera(
                new[] { true, true }, new[] { 0, 1 }), Is.True,
                "an enabled camera targeting an active secondary display owns that display");
            Assert.That(AndroidControllerRuntime.HasSecondaryDisplayCamera(
                new[] { true, false }, new[] { 1 }), Is.False,
                "an inactive secondary display is not owned");
        }

        /// <summary>Checks that a blocked renderer tells Java the reason without ever suspending phone scaling.</summary>
        [Test]
        public void DisplaySession_BlockedOutputNeverAcquiresOverride()
        {
            var calls = new List<string>();
            var bridge = new FakeBridge(calls) { Pending = 42 };
            var session = new ExternalDisplaySession(bridge, new FakeHost(calls), () => 0f, Available);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.VulkanUnavailable);
            session.OnPreUpdate();
            Assert.That(calls, Is.EqualTo(new[] { "display True 90 60 1" }));
            Assert.That(session.HoldsDisplay, Is.False);
            Assert.That(session.OutputRequested, Is.False);
        }

        /// <summary>
        /// Checks that handheld scaling keeps working with external output switched on while no monitor is connected: the
        /// override is never acquired and only the configuration reaches Java.
        /// </summary>
        [Test]
        public void DisplaySession_OutputOnWithoutMonitorKeepsPhoneScaling()
        {
            var calls = new List<string>();
            var now = 0f;
            var session = new ExternalDisplaySession(new FakeBridge(calls), new FakeHost(calls), () => now, Available);
            session.Configure(true, 270, 120, ExternalDisplayAvailability.Available);
            for (; now < 3f; now += .1f)
            {
                session.OnPreUpdate();
            }
            Assert.That(calls, Is.EqualTo(new[] { "display True 270 120 0" }));
            Assert.That(session.OutputRequested, Is.True);
            Assert.That(session.HoldsDisplay, Is.False, "phone scaling is not suspended without a waiting display");
            Assert.That(session.ExternalActive, Is.False);
        }

        /// <summary>
        /// Checks the hotplug handshake: the availability is checked again and the override acquired before Java is
        /// authorized to bind; after the unplug the override is released only once Java detached and the phone buffer was
        /// validated, with the validated phone size.
        /// </summary>
        [Test]
        public void DisplaySession_HotplugAcquiresOverrideBeforeBindAndReleasesAfterPhoneValidation()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls);
            var host = new FakeHost(calls);
            var checks = 0;
            var session = new ExternalDisplaySession(bridge, host, () => now, () =>
            {
                checks++;
                return ExternalDisplayAvailability.Available;
            });
            var restored = 0;
            session.PhoneRestored += () => restored++;
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            Advance(session, ref now, .5f);

            bridge.Pending = 42;
            Advance(session, ref now, .1f);
            Assert.That(checks, Is.EqualTo(1), "the renderer is checked again before binding");
            Assert.That(calls, Is.EqualTo(new[] { "display True 90 60 0", "override True", "authorize 42" }),
                "the override is acquired before Java may bind");
            Assert.That(session.HoldsDisplay, Is.True);

            bridge.Pending = 0;
            bridge.Session = 7;
            bridge.Epoch = 1;
            host.RenderingWidth = 1080;
            host.RenderingHeight = 1920;
            Advance(session, ref now, 2f);
            Assert.That(session.ExternalActive, Is.True);

            bridge.Session = 0;
            bridge.Epoch = 2;
            Advance(session, ref now, .3f);
            Assert.That(calls, Has.No.Member("override False 1080 2400"), "the former external buffer is not the phone size");
            host.RenderingWidth = PhoneWidth;
            host.RenderingHeight = PhoneHeight;
            Advance(session, ref now, 2f);
            Assert.That(calls[calls.Count - 1], Is.EqualTo("override False 1080 2400"), "released with the validated phone size");
            Assert.That(restored, Is.EqualTo(1));
            Assert.That(session.HoldsDisplay, Is.False);
            Assert.That(session.ExternalActive, Is.False);

            var count = calls.Count;
            Advance(session, ref now, 1f);
            Assert.That(calls.Count, Is.EqualTo(count), "the phone keeps its scaling with output still on");
        }

        /// <summary>
        /// Checks "Show game on phone" with an external buffer of the phone's own dimensions and a phone holder that
        /// becomes ready late: while Java reports <see cref="ExternalDisplayOwnership.Returning"/>, the override stays
        /// held, the external layout is inactive, and neither a resolution request nor a scaler release happens, even
        /// though every buffer sample already matches the phone; once Java reports zero, the phone is restored cleanly.
        /// </summary>
        [Test]
        public void DisplaySession_ReturningWithEqualDimensions_WaitsForPhoneSurface()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls);
            var host = new FakeHost(calls);
            var session = new ExternalDisplaySession(bridge, host, () => now, Available);
            var restored = 0;
            session.PhoneRestored += () => restored++;
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            bridge.Pending = 42;
            Advance(session, ref now, .1f);
            bridge.Pending = 0;
            bridge.Session = 7;
            bridge.Epoch = 1;
            Advance(session, ref now, 2f);
            Assert.That(session.ExternalActive, Is.True);
            var external = calls.Count;

            // The detach was accepted; the phone holder is not ready yet. Every buffer sample matches the phone.
            bridge.Session = ExternalDisplayOwnership.Returning;
            bridge.Epoch = 2;
            for (var end = now + ExternalDisplayOwnership.StaleBufferTimeout + 3f; now < end; now += .1f)
            {
                session.OnPreUpdate();
                Assert.That(session.HoldsDisplay, Is.True, "phone scaling stays suspended while returning");
                Assert.That(session.ExternalActive, Is.False, "the dashboard layout is not kept while returning");
            }
            var returning = calls.GetRange(external, calls.Count - external);
            Assert.That(returning.FindAll(call => call.StartsWith("resolution")), Is.Empty,
                "no resolution request while the phone surface is not ready");
            Assert.That(returning.FindAll(call => call.StartsWith("override False")), Is.Empty,
                "no scaler release while the phone surface is not ready");
            Assert.That(restored, Is.Zero);

            // Java confirmed the phone surface.
            bridge.Session = 0;
            Advance(session, ref now, 2f);
            Assert.That(calls[calls.Count - 1], Is.EqualTo("override False 1080 2400"), "released with the phone size");
            Assert.That(restored, Is.EqualTo(1));
            Assert.That(session.HoldsDisplay, Is.False);
            Assert.That(session.ExternalActive, Is.False);
        }

        /// <summary>
        /// Checks that the override stays held while an authorized display has not been bound yet, even though the phone
        /// buffer is valid, and is released once Java drops the display without binding it.
        /// </summary>
        [Test]
        public void DisplaySession_ReleaseWaitsForAuthorizedDisplay()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls) { Pending = 42 };
            var session = new ExternalDisplaySession(bridge, new FakeHost(calls), () => now, Available);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            Advance(session, ref now, 2f);
            Assert.That(calls, Has.Member("authorize 42"));
            Assert.That(calls, Has.No.Member("override False 1080 2400"), "Java may still bind the authorized display");
            Assert.That(session.HoldsDisplay, Is.True);

            bridge.Pending = 0;
            Advance(session, ref now, .2f);
            Assert.That(calls[calls.Count - 1], Is.EqualTo("override False 1080 2400"));
            Assert.That(session.HoldsDisplay, Is.False);
        }

        /// <summary>
        /// Checks that switching output off while an external display owns the output releases nothing before Java
        /// detached, and releases after the phone buffer was validated.
        /// </summary>
        [Test]
        public void DisplaySession_OutputOffWaitsForJavaDetach()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls) { Pending = 42 };
            var host = new FakeHost(calls);
            var session = new ExternalDisplaySession(bridge, host, () => now, Available);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            Advance(session, ref now, .1f);
            bridge.Pending = 0;
            bridge.Session = 7;
            bridge.Epoch = 1;
            host.RenderingWidth = 1080;
            host.RenderingHeight = 1920;
            Advance(session, ref now, 1f);

            session.Stop();
            Advance(session, ref now, 2f);
            Assert.That(calls, Has.No.Member("override False 1080 2400"), "Java has not detached yet");
            Assert.That(session.HoldsDisplay, Is.True);

            bridge.Session = 0;
            bridge.Epoch = 2;
            host.RenderingWidth = PhoneWidth;
            host.RenderingHeight = PhoneHeight;
            Advance(session, ref now, 2f);
            Assert.That(calls, Has.Member("override False 1080 2400"));
            Assert.That(session.HoldsDisplay, Is.False);
            Assert.That(calls, Has.Member("display False 90 60 0"));
        }

        /// <summary>Checks that a renderer blocked at hotplug, such as Unity's own secondary window, is never authorized.</summary>
        [Test]
        public void DisplaySession_BlockedAtHotplugIsNotAuthorized()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls);
            var session = new ExternalDisplaySession(bridge, new FakeHost(calls), () => now,
                () => ExternalDisplayAvailability.SecondaryDisplayActive);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            bridge.Pending = 42;
            Advance(session, ref now, 1f);
            Assert.That(calls, Is.EqualTo(new[] { "display True 90 60 0", "display True 90 60 3" }));
            Assert.That(session.HoldsDisplay, Is.False);
        }

        /// <summary>
        /// Checks that a failed authorization call into Java releases the override it acquired, because nothing can bind
        /// without it, and that the waiting display is authorized again on the poll backoff.
        /// </summary>
        [Test]
        public void DisplaySession_FailedAuthorizationReleasesOverrideAndRetries()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls) { AuthorizeFailures = 1 };
            var session = new ExternalDisplaySession(bridge, new FakeHost(calls), () => now, Available);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            bridge.Pending = 42;
            Advance(session, ref now, .1f);
            Assert.That(calls, Is.EqualTo(new[] { "display True 90 60 0", "override True", "override False 0 0" }),
                "the override is released at once when Java was never authorized");
            Assert.That(session.HoldsDisplay, Is.False);

            Advance(session, ref now, 2f);
            Assert.That(calls, Is.EqualTo(new[]
            {
                "display True 90 60 0", "override True", "override False 0 0", "override True", "authorize 42",
            }), "the candidate is authorized again after the backoff");
            Assert.That(session.HoldsDisplay, Is.True);

            bridge.Pending = 0;
            Advance(session, ref now, 1f);
            Assert.That(calls[calls.Count - 1], Is.EqualTo("override False 1080 2400"), "the retried route releases normally");
            Assert.That(session.HoldsDisplay, Is.False);
        }

        /// <summary>
        /// Checks that Unity's own secondary display window blocks external output only while it is active: once it
        /// closed, Java is configured as available again and the waiting display is authorized.
        /// </summary>
        [Test]
        public void DisplaySession_TemporaryBusyRecoversOnLaterHotplug()
        {
            var calls = new List<string>();
            var now = 0f;
            var bridge = new FakeBridge(calls);
            var busy = true;
            var session = new ExternalDisplaySession(bridge, new FakeHost(calls), () => now,
                () => busy ? ExternalDisplayAvailability.SecondaryDisplayActive : ExternalDisplayAvailability.Available);
            session.Configure(true, 90, 60, ExternalDisplayAvailability.Available);
            bridge.Pending = 42;
            Advance(session, ref now, 2f);
            Assert.That(calls, Is.EqualTo(new[] { "display True 90 60 0", "display True 90 60 3" }));
            Assert.That(session.OutputRequested, Is.False, "the busy renderer blocks the bind");

            busy = false;
            Advance(session, ref now, ExternalDisplaySession.BusyRecheckInterval + .2f);
            Assert.That(calls, Is.EqualTo(new[]
            {
                "display True 90 60 0", "display True 90 60 3", "display True 90 60 0", "override True", "authorize 42",
            }), "the cleared block lets the later hotplug check authorize the display");
            Assert.That(session.OutputRequested, Is.True);
            Assert.That(session.HoldsDisplay, Is.True);
        }

        /// <summary>
        /// Checks that the dashboard resolves the scene from the real Unity scene name, including <c>Practice</c>, labels
        /// it with the same name, and keeps the fallback for an unknown name.
        /// </summary>
        [Test]
        public void Stats_SceneNames()
        {
            var practice = DashboardStatsBridge.ResolveScene("Practice", MajScenes.Title);
            Assert.That(practice, Is.EqualTo(MajScenes.Practice));
            Assert.That(DashboardStatsBridge.SceneName(practice), Is.EqualTo("Practice"));
            Assert.That(DashboardStatsBridge.ResolveScene("Title", MajScenes.Game), Is.EqualTo(MajScenes.Title));
            Assert.That(DashboardStatsBridge.ResolveScene("Unknown", MajScenes.Game), Is.EqualTo(MajScenes.Game));
            Assert.That(DashboardStatsBridge.SceneName(MajScenes.Title), Is.EqualTo("Title"));
            Assert.That(DashboardStatsBridge.SceneName(MajScenes.TotalResult), Is.EqualTo("TotalResult"));
        }

        /// <summary>
        /// Checks that USB-only mode creates no dashboard statistics, so no result is captured and no artwork is read back
        /// or encoded, and that switching external output off stops a running capture.
        /// </summary>
        [Test]
        public void Stats_OnlyWhileExternalOutputIsOn()
        {
            var calls = new List<string>();
            var created = 0;
            Func<DashboardStatsBridge> create = () =>
            {
                created++;
                return new DashboardStatsBridge(new FakeBridge(calls), () => 0f);
            };
            Assert.That(AndroidControllerRuntime.SyncStats(null, false, create), Is.Null);
            Assert.That(created, Is.EqualTo(0), "USB-only mode never subscribes to results");

            var stats = AndroidControllerRuntime.SyncStats(null, true, create)!;
            try
            {
                Assert.That(stats.IsCapturing, Is.True);
                Assert.That(AndroidControllerRuntime.SyncStats(stats, true, create), Is.SameAs(stats));
                Assert.That(created, Is.EqualTo(1));
            }
            finally
            {
                Assert.That(AndroidControllerRuntime.SyncStats(stats, false, create), Is.Null);
            }
            Assert.That(stats.IsCapturing, Is.False, "switching output off unsubscribes from results");
            Assert.That(calls, Is.Empty);
        }

        /// <summary>Resolves an available renderer.</summary>
        /// <returns><see cref="ExternalDisplayAvailability.Available"/>.</returns>
        private static int Available()
        {
            return ExternalDisplayAvailability.Available;
        }

        /// <summary>Polls a display session every 100 ms for the given time.</summary>
        /// <param name="session">The session.</param>
        /// <param name="now">The clock read by the session; advanced in place.</param>
        /// <param name="seconds">The time to advance.</param>
        private static void Advance(ExternalDisplaySession session, ref float now, float seconds)
        {
            var end = now + seconds;
            for (; now < end; now += .1f)
            {
                session.OnPreUpdate();
            }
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

        /// <summary>Records the Java display calls and reports a scripted display route.</summary>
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

            /// <summary>Gets or sets the waiting external display reported to Unity, or zero.</summary>
            public long Pending { get; set; }
            /// <summary>Gets or sets the external display session that owns the output, or zero.</summary>
            public long Session { get; set; }
            /// <summary>Gets or sets the route epoch.</summary>
            public long Epoch { get; set; }
            /// <summary>Gets or sets the number of upcoming authorization calls that fail.</summary>
            public int AuthorizeFailures { get; set; }

            /// <inheritdoc/>
            public void SetExternalDisplay(bool output, int rotationDegrees, int frameRate, int availability)
            {
                _calls.Add($"display {output} {rotationDegrees} {frameRate} {availability}");
            }

            /// <inheritdoc/>
            public long DisplaySession()
            {
                return Session;
            }

            /// <inheritdoc/>
            public long DisplayPending()
            {
                return Pending;
            }

            /// <inheritdoc/>
            /// <exception cref="InvalidOperationException">An authorization failure was scripted.</exception>
            public void AuthorizeExternalDisplay(long candidate)
            {
                if (AuthorizeFailures > 0)
                {
                    AuthorizeFailures--;
                    throw new InvalidOperationException("Scripted authorization failure");
                }
                _calls.Add($"authorize {candidate}");
            }

            /// <inheritdoc/>
            public long DisplayEpoch()
            {
                return Epoch;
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
                _calls.Add("stats");
            }

            /// <inheritdoc/>
            public bool SetArtwork(int kind, byte[] png)
            {
                _calls.Add("artwork " + kind);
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

        /// <summary>A phone with a 1080x2400 display whose rendering buffer the test sets, recording override changes.</summary>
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
            /// <summary>Gets or sets the rendering width of the main display; the phone width by default.</summary>
            public int RenderingWidth { get; set; } = PhoneWidth;
            /// <summary>Gets or sets the rendering height of the main display; the phone height by default.</summary>
            public int RenderingHeight { get; set; } = PhoneHeight;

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
