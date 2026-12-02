#nullable enable
using System;
using MajdataPlay.Diagnostics;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Settings;
using MajdataPlay.Utils;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace MajdataPlay.IO.AndroidController
{
    /// <summary>
    /// Coordinates the Android USB controller feature from the Android settings under <see cref="IOOptions"/>. While the
    /// master switch is off the runtime is dormant: it holds no session, installs no work in the game loop beyond a null
    /// check, never suspends phone scaling and makes no Java call. Switching it on starts the controller device session
    /// (through <see cref="GameDeviceManager"/>), delivers the dashboard text and saved layout, keeps the phone in portrait,
    /// and routes Unity's output to an external display when that option is on and the renderer allows it. Switching it
    /// off stops all of that, restores the orientation, and keeps following the display only until the phone buffer
    /// settled. Main thread only.
    /// </summary>
    internal static class AndroidControllerRuntime
    {
        /// <summary>The interval between dashboard layout change polls, in seconds.</summary>
        private const float LayoutPollInterval = .5f;

        /// <summary>The backoff of the layout delivery and storage.</summary>
        private static readonly AndroidControllerRetry s_layoutRetry = new(1f, 30f);
        /// <summary>Whether <see cref="Initialize"/> ran.</summary>
        private static bool s_initialized;
        /// <summary>The Java session calls, created once.</summary>
        private static IAndroidDashboardBridge? s_bridge;
        /// <summary>The display routing; kept after the feature stops until the phone buffer settled.</summary>
        private static ExternalDisplaySession? s_display;
        /// <summary>The dashboard text delivery, or null while the feature is off.</summary>
        private static DashboardTextSync? s_text;
        /// <summary>The dashboard statistics, or null while the feature or external display output is off.</summary>
        private static DashboardStatsBridge? s_stats;
        /// <summary>The active scene, resolved from the Unity scene name while the feature is on.</summary>
        private static MajScenes s_scene;
        /// <summary>The dashboard layout storage, or null while the feature is off.</summary>
        private static DashboardLayoutStorage? s_layout;
        /// <summary>Whether the saved layout still has to reach Java.</summary>
        private static bool s_layoutLoadPending;
        /// <summary>A layout change Java reported that is not saved yet.</summary>
        private static string? s_layoutChange;
        /// <summary>The time of the next layout change poll.</summary>
        private static float s_nextLayoutPoll;
        /// <summary>The screen orientation captured when the feature started.</summary>
        private static ScreenOrientation s_savedOrientation;
        /// <summary>Scratch buffer for inspecting enabled cameras without per-call allocations.</summary>
        private static Camera[] s_cameras = Array.Empty<Camera>();

        /// <summary>Gets whether the feature is on in this session.</summary>
        public static bool IsActive => s_text is not null;

        /// <summary>
        /// Applies the settings once after the language and the input devices were initialized. Does nothing outside the
        /// Android player or while the feature is off.
        /// </summary>
        internal static void Initialize()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (s_initialized)
            {
                return;
            }
            s_initialized = true;
            ApplySettings();
#endif
        }

        /// <summary>
        /// Applies the current Android USB controller settings: starts or stops the device session and the dashboard, and
        /// reconfigures external output. Called after a real edit of one of the Android USB controller options.
        /// </summary>
        internal static void ApplySettings()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!s_initialized)
            {
                return;
            }
            if (MajEnv.SystemSettings.IO.AndroidUsbControllerEnabled)
            {
                // The device session starts the Java session; the dashboard and display calls follow it.
                GameDeviceManager.ApplyAndroidUsbControllerSetting();
                var bridge = s_bridge ??= new AndroidDashboardBridge();
                Start(bridge);
                // The statistics and artwork only feed the dashboard shown while the game runs on an external display.
                s_stats = SyncStats(s_stats, MajEnv.SystemSettings.IO.ExternalDisplayOutput,
                    () => new DashboardStatsBridge(bridge, () => Time.unscaledTime));
                ConfigureDisplay();
            }
            else
            {
                // Release the external output first; stopping the device session then ends the Java session.
                Stop();
                GameDeviceManager.ApplyAndroidUsbControllerSetting();
            }
#else
            GameDeviceManager.ApplyAndroidUsbControllerSetting();
#endif
        }

        /// <summary>
        /// Observes external display ownership before input, timing and layout read it. A single null check while the
        /// feature is off and no display is being released.
        /// </summary>
        internal static void OnPreUpdate()
        {
            var display = s_display;
            if (display is null)
            {
                return;
            }
            display.OnPreUpdate();
            ExternalDisplayLayout.SetActive(display.ExternalActive);
            if (s_text is null && !display.HoldsDisplay)
            {
                // The feature stopped and the phone buffer settled: the runtime is dormant again.
                display.PhoneRestored -= OnPhoneRestored;
                s_display = null;
                ExternalDisplayLayout.SetActive(false);
            }
        }

        /// <summary>
        /// Delivers pending dashboard text, samples statistics while external output is on, and saves layout changes.
        /// A single null check while the feature is off.
        /// </summary>
        internal static void OnLateUpdate()
        {
            var text = s_text;
            if (text is null)
            {
                return;
            }
            text.Flush();
            s_stats?.Update(s_scene, Majdata<GamePlayManager>.Instance, Majdata<ObjectCounter>.Instance,
                ExternalDisplayLayout.IsActive);
            PollLayout(Time.unscaledTime);
        }

        /// <summary>
        /// Passes a changed game frame rate to the external window. Returns whether the external window owns the output,
        /// in which case the phone refresh request must not be changed; while the feature is off it returns false at once.
        /// </summary>
        /// <param name="frameRate">The selected game frame rate.</param>
        /// <returns>True while an external display owns Unity's output.</returns>
        internal static bool RoutesFrameRate(int frameRate)
        {
            if (s_text is null || s_display is null)
            {
                return false;
            }
            ConfigureDisplay();
            return s_display.ExternalActive;
        }

        /// <summary>Starts the dashboard owners and captures the orientation; does nothing when already started.</summary>
        /// <param name="bridge">The Java session calls.</param>
        private static void Start(IAndroidDashboardBridge bridge)
        {
            if (s_text is not null)
            {
                return;
            }
            Func<float> clock = () => Time.unscaledTime;
            if (s_display is null)
            {
                s_display = new ExternalDisplaySession(bridge, new UnityExternalDisplayHost(bridge), clock, ResolveAvailability);
                s_display.PhoneRestored += OnPhoneRestored;
            }
            s_text = new DashboardTextSync(bridge, clock);
            s_scene = DashboardStatsBridge.ResolveScene(SceneManager.GetActiveScene().name, SceneSwitcher.CurrentScene);
            SceneManager.activeSceneChanged += OnActiveSceneChanged;
            s_layout = new DashboardLayoutStorage(MajEnv.PersistentDirectory);
            s_layoutLoadPending = true;
            s_layoutChange = null;
            s_nextLayoutPoll = 0;
            s_text.Flush();
            s_savedOrientation = Screen.orientation;
            Screen.orientation = ScreenOrientation.Portrait;
            MajDebug.LogInfo(nameof(AndroidControllerRuntime), "Android USB controller runtime started");
        }

        /// <summary>Stops the dashboard owners, requests the phone output and restores the orientation.</summary>
        private static void Stop()
        {
            if (s_text is null)
            {
                return;
            }
            PollLayout(float.MaxValue);
            s_display?.Stop();
            s_text.Dispose();
            s_stats = SyncStats(s_stats, false, null);
            s_text = null;
            SceneManager.activeSceneChanged -= OnActiveSceneChanged;
            s_layout = null;
            Screen.orientation = s_savedOrientation;
            MajDebug.LogInfo(nameof(AndroidControllerRuntime), "Android USB controller runtime stopped");
        }

        /// <summary>Sends the external display settings, the renderer availability and the game frame rate to Java.</summary>
        private static void ConfigureDisplay()
        {
            var display = s_display;
            if (display is null)
            {
                return;
            }
            var io = MajEnv.SystemSettings.IO;
            var availability = ResolveAvailability();
            if (io.ExternalDisplayOutput && availability != ExternalDisplayAvailability.Available)
            {
                MajDebug.LogWarning(nameof(AndroidControllerRuntime),
                    $"External display output blocked ({availability}) with {SystemInfo.graphicsDeviceType}; the game stays on the phone");
            }
            display.Configure(io.ExternalDisplayOutput, IOOptions.ToDegrees(io.ExternalDisplayRotation),
                MajEnv.SystemSettings.Rendering.FPSLimit, availability);
        }

        /// <summary>
        /// Creates the dashboard statistics while external display output is on and disposes them while it is off, so
        /// USB-only mode never subscribes to results, reads statistics or encodes artwork.
        /// </summary>
        /// <param name="stats">The current statistics, or null.</param>
        /// <param name="externalOutput">Whether external display output is on.</param>
        /// <param name="create">Creates the statistics; only called when they are needed and missing.</param>
        /// <returns>The statistics to keep, or null.</returns>
        internal static DashboardStatsBridge? SyncStats(DashboardStatsBridge? stats, bool externalOutput,
                                                        Func<DashboardStatsBridge>? create)
        {
            if (!externalOutput)
            {
                stats?.Dispose();
                return null;
            }
            return stats ?? create?.Invoke();
        }

        /// <summary>Resolves the renderer availability of external output for the current graphics backend.</summary>
        /// <returns>One of the codes of <see cref="ExternalDisplayAvailability"/>.</returns>
        private static int ResolveAvailability()
        {
            return ExternalDisplayAvailability.Resolve(SystemInfo.graphicsDeviceType, IsSecondaryDisplayActive());
        }

        /// <summary>Tracks the active scene by its Unity name, which also resolves the practice scene.</summary>
        /// <param name="previous">The previously active scene.</param>
        /// <param name="next">The newly active scene.</param>
        private static void OnActiveSceneChanged(Scene previous, Scene next)
        {
            s_scene = DashboardStatsBridge.ResolveScene(next.name, s_scene);
        }

        /// <summary>
        /// Returns whether an enabled Unity camera renders to an active secondary display. With
        /// <c>AndroidDisplayOptions.DetectPresentationDisplay</c> enabled in upstream project settings, Unity exposes an
        /// attached HDMI/USB-C monitor as <c>Display.displays[1]</c> with <c>active == true</c> even when no camera
        /// targets it and the monitor is merely mirroring the phone, so display presence alone must not block external
        /// output.
        /// </summary>
        /// <returns>True when an enabled camera renders directly to an active secondary display.</returns>
        private static bool IsSecondaryDisplayActive()
        {
            var displays = Display.displays;
            if (displays.Length <= 1)
            {
                return false;
            }
            var hasActiveSecondary = false;
            for (var i = 1; i < displays.Length; i++)
            {
                if (displays[i].active)
                {
                    hasActiveSecondary = true;
                    break;
                }
            }
            if (!hasActiveSecondary)
            {
                return false;
            }
            var count = Camera.allCamerasCount;
            if (count <= 0)
            {
                return false;
            }
            if (s_cameras.Length < count)
            {
                s_cameras = new Camera[count];
            }
            var filled = Camera.GetAllCameras(s_cameras);
            var owned = false;
            for (var i = 0; i < filled; i++)
            {
                var camera = s_cameras[i];
                if (camera != null && camera.isActiveAndEnabled && camera.targetTexture == null)
                {
                    var target = camera.targetDisplay;
                    if (target > 0 && target < displays.Length && displays[target].active)
                    {
                        owned = true;
                        break;
                    }
                }
            }
            Array.Clear(s_cameras, 0, filled);
            return owned;
        }

        /// <summary>
        /// Evaluates whether any display-bound camera targets an active secondary display. Exposed for unit tests.
        /// </summary>
        /// <param name="displayActive">Per-display active flags, indexed by Unity display index.</param>
        /// <param name="cameraTargetDisplays">The <see cref="Camera.targetDisplay"/> values of enabled non-RenderTexture cameras.</param>
        /// <returns>True when at least one camera targets an active secondary display.</returns>
        internal static bool HasSecondaryDisplayCamera(ReadOnlySpan<bool> displayActive, ReadOnlySpan<int> cameraTargetDisplays)
        {
            for (var i = 0; i < cameraTargetDisplays.Length; i++)
            {
                var target = cameraTargetDisplays[i];
                if (target > 0 && target < displayActive.Length && displayActive[target])
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>Reapplies the phone refresh request once the phone owns the output again.</summary>
        private static void OnPhoneRestored()
        {
            GameManager.SetFrameRate(MajEnv.SystemSettings.Rendering.FPSLimit);
        }

        /// <summary>Delivers the saved layout once and saves the layout changes Java reports, on one backoff.</summary>
        /// <param name="now">The current time in seconds; <see cref="float.MaxValue"/> forces a final poll.</param>
        private static void PollLayout(float now)
        {
            var bridge = s_bridge;
            var storage = s_layout;
            if (bridge is null || storage is null || now < s_nextLayoutPoll || !s_layoutRetry.IsReady(now))
            {
                return;
            }
            s_nextLayoutPoll = now + LayoutPollInterval;
            try
            {
                if (s_layoutLoadPending)
                {
                    bridge.SetDashboardLayout(storage.Load());
                    s_layoutLoadPending = false;
                }
                s_layoutChange = bridge.TakeDashboardLayoutChange() ?? s_layoutChange;
                if (s_layoutChange is not null)
                {
                    storage.Save(s_layoutChange);
                    s_layoutChange = null;
                }
                s_layoutRetry.Succeed();
            }
            catch (Exception e)
            {
                var delay = s_layoutRetry.Fail(Math.Min(now, Time.unscaledTime));
                MajDebug.LogWarning(nameof(AndroidControllerRuntime), $"Dashboard layout sync failed, retry in {delay:0.#}s: {e.Message}");
            }
        }
    }
}
