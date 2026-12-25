#nullable enable
using Godot;
using MajdataPlay.Rendering;
using MajdataPlay.Settings;
using System;
using System.Diagnostics;
using System.Linq;

namespace MajdataPlay
{
    /// <summary>Applies the shared rendering settings to the active Godot viewport.</summary>
    internal static class GameManager
    {
        /// <summary>Notifies source services that persist alongside the session settings.</summary>
        public static event EventHandler<EventArgs?>? OnSave;

        /// <summary>Notifies the original application services before stopping the host.</summary>
        public static event EventHandler<EventArgs?>? OnAppQuit;

        /// <summary>Notifies the native audio backend when the host is suspended or resumed.</summary>
        public static event EventHandler<bool>? OnAppPause;

        /// <summary>Forwards the Godot application lifecycle to the original mobile audio manager.</summary>
        /// <param name="paused">Whether Android or iOS has paused this application.</param>
        internal static void PublishPause(bool paused)
        {
            OnAppPause?.Invoke(null, paused);
        }

        /// <summary>Dispatches the original application quit event once, containing failures of its handlers.</summary>
        internal static void PublishQuit()
        {
            try
            {
                OnAppQuit?.Invoke(null, null);
            }
            catch (Exception error)
            {
                Diagnostics.MajDebug.LogException(nameof(GameManager), error);
            }
            OnAppQuit = null;
            OnSave = null;
        }

        /// <summary>Publishes the original game save event at a successful host save boundary.</summary>
        internal static void PublishSave()
        {
            OnSave?.Invoke(null, null);
        }

        /// <summary>Persists edits requested by the original menu controller.</summary>
        /// <param name="sender">The menu that changed the configuration.</param>
        internal static void RequestSave(object sender)
        {
            GodotPlayer.PlayerSession.Instance.Save();
        }

#if TOOLS
        /// <summary>Gets whether View mode was requested for the slide test scene instead of the editor preview.</summary>
        internal static bool IsSlideTest { get; private set; }

#endif
        /// <summary>Enters the test or editor preview mode requested on the command line.</summary>
        /// <remarks>Like the source, the first match wins, whether or not Godot's "--" separator precedes it.</remarks>
        internal static void ApplyLaunchMode()
        {
            foreach (var argument in OS.GetCmdlineArgs().Concat(OS.GetCmdlineUserArgs()))
            {
                if (argument == "--test-mode")
                {
                    MajEnv.Mode = RunningMode.Test;
                    return;
                }
#if TOOLS
                if (argument == "--slide-test")
                {
                    // GameManager.EditorReturnScenePath opens this scene in View mode without changing the mods.
                    MajEnv.Mode = RunningMode.View;
                    IsSlideTest = true;
                    return;
                }
#endif
                if (argument == "--view-mode")
                {
                    MajEnv.Mode = RunningMode.View;
                    MajEnv.SystemSettings.Mod.AutoPlay = AutoplayModeOption.Enable;
                    return;
                }
            }
        }

        /// <summary>Sets the process priority that the source chooses when it leaves the startup scene.</summary>
        /// <remarks>Only Windows has these classes without elevated rights, and the source sets them only there.</remarks>
        internal static void ApplyProcessPriority()
        {
            if (!OperatingSystem.IsWindows())
            {
                return;
            }
            using var process = Process.GetCurrentProcess();
            process.PriorityClass = GetProcessPriority(MajEnv.Mode);
        }

        /// <summary>Selects the priority class of a running mode.</summary>
        /// <param name="mode">The mode requested on the command line.</param>
        /// <returns>A lowered class for the preview, which runs beside the chart editor, and a raised class otherwise.</returns>
        internal static ProcessPriorityClass GetProcessPriority(RunningMode mode)
        {
            return mode == RunningMode.View ? ProcessPriorityClass.BelowNormal : ProcessPriorityClass.AboveNormal;
        }

        /// <summary>Applies the application frame limit.</summary>
        /// <param name="fps">Requested frames per second, or zero for uncapped playback.</param>
        internal static void SetFrameRate(int fps)
        {
            if (!OS.HasFeature("headless") && DisplayServer.GetName() != "headless")
            {
                var limit = Math.Max(0, fps);
#if GODOT_PC
                // Unity ignores targetFrameRate on desktop players while vSyncCount is set.
                if (MajEnv.SystemSettings.Rendering.VSync)
                {
                    limit = 0;
                }
#endif
                Engine.MaxFps = limit;
#if GODOT_ANDROID
                try
                {
                    UnityEngine.AndroidJNI.InvokeAttached(() => GodotPlayer.Platform.Android.AndroidDisplayRate.SetFrameRate(fps));
                }
                catch (Exception error)
                {
                    Diagnostics.MajDebug.LogWarning(nameof(GameManager), $"Android refresh rate request failed ({error.GetType().Name}).");
                }
#endif
            }
        }

#if GODOT_PC
        /// <summary>Applies the Windows and macOS player settings at launch, leaving editor previews and View under host control.</summary>
        /// <param name="window">The root display of a desktop player.</param>
        internal static void ApplyScreenConfig(Window window)
        {
            if (OS.HasFeature("editor") || DisplayServer.GetName() == "headless")
            {
                return;
            }
            var options = MajEnv.SystemSettings.Rendering;
            // The source pins the window on Windows in every mode, including fullscreen and View.
            if (OperatingSystem.IsWindows() && options.Topmost)
            {
                window.AlwaysOnTop = true;
            }
            var isConfigurable = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
            if (!isConfigurable || MajEnv.Mode == RunningMode.View)
            {
                return;
            }
            var args = OS.GetCmdlineArgs();
            var specified = args.Any(arg => arg is "--windowed" or "--fullscreen" or "--maximized" or "--embedded");
            if (!specified)
            {
                var exclusive = options.ExclusiveFullScreen && OperatingSystem.IsWindows();
                window.Mode = (options.FullScreen, exclusive) switch
                {
                    (false, _) => Window.ModeEnum.Windowed,
                    (true, true) => Window.ModeEnum.ExclusiveFullscreen,
                    _ => Window.ModeEnum.Fullscreen
                };
            }
            if (window.Mode != Window.ModeEnum.Windowed)
            {
                return;
            }
            if (args.Contains("--resolution") || string.IsNullOrEmpty(options.Resolution))
            {
                return;
            }
            var parts = options.Resolution.ToLowerInvariant().Split('x');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var width) || !int.TryParse(parts[1], out var height))
            {
                return;
            }
            if (width > 0 && height > 0)
            {
                window.Size = new Vector2I(width, height);
            }
        }
#endif

        /// <summary>Applies the original effective preset to the Godot renderer.</summary>
        internal static void ApplyRenderingSettings()
        {
            var options = MajEnv.SystemSettings.Rendering;
            var values = options.GetEffectiveParameters();
            SetFrameRate(options.FPSLimit);
            if (DisplayServer.GetName() != "headless")
            {
                var mode = options.VSync ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
                DisplayServer.WindowSetVsyncMode(mode);
            }
            var tree = (SceneTree)Engine.GetMainLoop();
            var window = tree.Root;
            window.Msaa2D = values.MSAASamples switch
            {
                2 => Viewport.Msaa.Msaa2X,
                4 => Viewport.Msaa.Msaa4X,
                8 => Viewport.Msaa.Msaa8X,
                _ => Viewport.Msaa.Disabled
            };
            GodotPlayer.BackdropCapture.Reset();
            var outlineMode = options.GetEffectiveUIOutlineMode();
            if (outlineMode != UiOutlineTheme.Mode)
            {
                UiOutlineTheme.Configure(outlineMode);
            }
            else
            {
                UiOutlineTheme.RefreshMaterials();
            }
#if GODOT_ANDROID
            GodotPlayer.Platform.Android.AndroidDisplay.Sample();
            MajAndroidDisplayResolution.Configure(options.CompatibilityMode ? 100 : options.SystemResolutionScaling);
#endif
            GodotPlayer.PlayerSession.Instance.RefreshTarget(true);
        }

        /// <summary>Maps the source scene resolution to Godot's root render target without changing the cabinet reference.</summary>
        /// <param name="window">The root presentation window.</param>
        /// <param name="reference">The unscaled size of the Unity display.</param>
        /// <param name="view">Whether the editor preview owns the landscape output.</param>
        internal static void ApplyRenderTarget(Window window, Vector2I reference, bool view)
        {
            var size = window.Size;
            if (size.X <= 0 || size.Y <= 0)
            {
                MajRenderDiagnostics.Invalidate();
                return;
            }
            var settings = MajEnv.SystemSettings.Rendering.GetEffectiveParameters();
            var scale = MajRenderScale.Effective(settings.RenderScale / 100f);
            scale = MajRenderScale.LimitToTextureSize(scale, size.X, size.Y);
            var target = new Vector2I(MajRenderScale.ScaledDimension(size.X, scale),
                MajRenderScale.ScaledDimension(size.Y, scale));
            var scaled = !view && target != size;
            if (scaled)
            {
                window.ContentScaleAspect = Window.ContentScaleAspectEnum.Ignore;
                window.ContentScaleSize = target;
                window.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
            }
            else
            {
                window.ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
                window.ContentScaleSize = reference;
                window.ContentScaleAspect = view ? Window.ContentScaleAspectEnum.Keep : Window.ContentScaleAspectEnum.Expand;
                target = size;
            }
            var bias = MajRenderScale.MipBias(target.X, size.X);
            window.TextureMipmapBias = settings.MipmapBias + bias.X;
            var status = settings.ResolveToScreen
                ? MajRenderOutputStatus.IntermediateNativeUnavailable
                : MajRenderOutputStatus.IntermediateRequested;
#if GODOT_ANDROID
            Diagnostics.MajDebug.LogDebug(nameof(GameManager),
                $"Display buffer {size.X}x{size.Y}, scene {target.X}x{target.Y}, system scaling {MajAndroidDisplayResolution.Status}.");
#endif
            MajRenderDiagnostics.PublishDimensions(size.X, size.Y, target.X, target.Y);
            MajRenderDiagnostics.Publish(scaled ? MajRenderOutputStatus.IntermediateScaled : status);
        }
    }
}
