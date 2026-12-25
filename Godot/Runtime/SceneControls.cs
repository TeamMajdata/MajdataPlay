#nullable enable
using Godot;
using MajdataPlay.Behaviours.UI;
using MajdataPlay.IO;
using MajdataPlay.Misc.Base;
using MajdataPlay.Rendering;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Bridges activation and pointer events on the converted controls.</summary>
    internal static class SceneControls
    {
        /// <summary>Original quality-aware images retained only for the active canvas.</summary>
        private static readonly List<CanvasImage> Images = new();

        /// <summary>Links the pooled cover frames to their converted glass materials.</summary>
        private static readonly Dictionary<Control, CanvasImage> Frames = new();

        /// <summary>Publishes a selection change after the source ring and cover sizes have both been applied.</summary>
        /// <param name="control">The cover frame controlled by the source displayer.</param>
        internal static void RefreshInlay(Control control)
        {
            if (Frames.TryGetValue(control, out var frame))
            {
                frame.RefreshInlay();
            }
        }

        /// <summary>Registers an exported scene or dynamic prefab's source graphic.</summary>
        /// <param name="control">Root or child which may carry a QualityUiImage.</param>
        private static void BindImage(Control control)
        {
            var ordered = control.HasMeta("draw_queue") || control.HasMeta("liquid_queue");
            if (ordered || control.HasMeta("ui_shader"))
            {
                var image = new CanvasImage(control);
                Images.Add(image);
                if (control.HasMeta("cover_frame"))
                {
                    Frames.Add(control, image);
                }
                UiOutlineTheme.Register(image);
            }
        }

        /// <summary>Marquees bound to the current scene's original text controls.</summary>
        private static readonly List<TMPMarqueeText> Marquees = new();

        /// <summary>Original button controllers attached to the current scene's converted rectangles.</summary>
        private static readonly Dictionary<Control, ButtonAnimation> Buttons = new();

        /// <summary>Binds resolved graphic and interaction overrides at scene initialization.</summary>
        /// <param name="canvas">The converted scene canvas.</param>
        internal static void BindControls(Control canvas)
        {
            BackdropCapture.Attach(canvas);
            BindImage(canvas);
            foreach (var node in canvas.FindChildren("*", nameof(Control), true, false))
            {
                BindImage((Control)node);
                if (node is Label text)
                {
                    SceneText.AllowOverflow(text);
                }
                if (node is Label label && label.HasMeta("marquee"))
                {
                    Marquees.Add(new TMPMarqueeText(label));
                }
                if (node is Control spinner && spinner.HasMeta("spinner_speed"))
                {
                    LoadingSpinner.Attach(spinner);
                }
                if (node is Control panel && panel.HasMeta("content_fit"))
                {
                    // The text child's draw signal keeps the fitter alive until the scene is freed.
                    _ = new ContentFitter(panel);
                }
                if (node is Control control && control.HasMeta("bindButton"))
                {
                    Buttons.Add(control, new ButtonAnimation(control));
                }
            }
        }

        /// <summary>Refreshes all glass sampling regions after a display or layout change.</summary>
        internal static void RefreshCapture()
        {
            foreach (var image in Images)
            {
                image.RefreshClip();
            }
        }

        /// <summary>Observes a controller's existing input sample without consuming it twice.</summary>
        /// <param name="control">The button that gives visual feedback.</param>
        /// <param name="binding">The original action associated with the button.</param>
        internal static void Observe(Control control, UiActionBinding binding)
        {
            if (Buttons.TryGetValue(control, out var button))
            {
                button.Observe(binding);
            }
        }

        /// <summary>Updates the original observers after routing this publication to the active scene.</summary>
        /// <param name="delta">Frame duration supplied to active marquees.</param>
        internal static void UpdateControls(float delta)
        {
            foreach (var marquee in Marquees)
            {
                marquee.Update(delta);
            }
            foreach (var button in Buttons.Values)
            {
                button.LateUpdate();
            }
        }

        /// <summary>Stops animations and drops all references to the departing canvas.</summary>
        internal static void ReleaseControls()
        {
            foreach (var button in Buttons.Values)
            {
                button.Dispose();
            }
            Buttons.Clear();
            Marquees.Clear();
            foreach (var image in Images)
            {
                UiOutlineTheme.Unregister(image);
            }
            Frames.Clear();
            Images.Clear();
            BackdropCapture.Detach();
        }

        /// <summary>Cancels an exported animation if the engine still owns it.</summary>
        /// <param name="motion">The previous tween, which may already have finished.</param>
        internal static void TryCancel(this Tween? motion)
        {
            if (motion != null && motion.IsValid())
            {
                motion.Kill();
            }
        }

        /// <summary>Applies GameObject activation to the corresponding Godot control.</summary>
        /// <param name="control">The source control.</param>
        /// <param name="active">Whether the source stage exposes this control.</param>
        internal static void SetActive(this Control control, bool active)
        {
            if (Buttons.TryGetValue(control, out var button))
            {
                button.SetActive(active);
                return;
            }
            if (active && control.ProcessMode == Node.ProcessModeEnum.Disabled)
            {
                control.ProcessMode = Node.ProcessModeEnum.Inherit;
            }
            control.Visible = active;
        }

        /// <summary>Dispatches one original button command even when a sensor overlaps its target.</summary>
        /// <param name="control">The authored target rectangle.</param>
        /// <param name="action">Command associated with the button.</param>
        /// <param name="onPress">True for commands bound to the original pressed event.</param>
        internal static void Bind(Control control, Action action, bool onPress = false)
        {
            control.MouseFilter = Control.MouseFilterEnum.Stop;
            control.GuiInput += input =>
            {
                if (input.Device == InputEvent.DeviceIdEmulation)
                {
                    return;
                }
                var id = input switch
                {
                    InputEventMouseButton { ButtonIndex: MouseButton.Left } => -1,
                    InputEventScreenTouch touch => touch.Index,
                    _ => int.MinValue
                };
                if (id == int.MinValue)
                {
                    return;
                }
                if (input.IsPressed())
                {
                    PlayerSession.Instance.Controls.CapturePointer(id);
                }
                if (!input.IsCanceled() && input.IsPressed() == onPress)
                {
                    action();
                }
            };
        }
    }
}
