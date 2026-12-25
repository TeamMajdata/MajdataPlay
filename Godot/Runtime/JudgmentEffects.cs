#nullable enable
using Godot;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Slide;
using MajdataPlay.Scenes.Game.Parsing;
using MajdataPlay.Scenes.Game.Parsing.Slide;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajSimai;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Displays the original JudgeText and SlideOK sprites on the converted playfield.</summary>
    internal sealed class JudgmentEffects
    {
        /// <summary>Samples exported by Unity for the two text and three slide animations.</summary>
        private readonly Dictionary<string, (float Rate, Vector4[] Frames)> _clips = new();

        /// <summary>Sampled animation clips shared by all taps, breaks and touches in the round.</summary>
        private readonly Dictionary<string, HitClip> _hits = new(StringComparer.Ordinal);

        /// <summary>Gets the original pool used by the active note controller.</summary>
        private NoteEffectPool Pool { get; }

        /// <summary>Prewarmed particle cycle sampled from the original Hold_Effect prefab.</summary>
        private readonly HitClip _hold;

#if TOOLS
        /// <summary>Last visible emitter count for verbose editor validation.</summary>
        private int _visibleHolds;
#endif

        /// <summary>Scaled effect time, independent of the chart clock like the source animators.</summary>
        private float _time;

        /// <summary>One active effect per original pool slot.</summary>
        private readonly List<(float Time, int Slot, Transform2D Pose, HitClip Clip)> _active = new();

        /// <summary>The current single-instance firework request from the original effect pool.</summary>
        private (float Time, Transform2D Pose, HitClip Clip)? _firework;

        /// <summary>Grade and fast/late selectors from the Unity effect components.</summary>
        private readonly TapEffectDisplayer _tap = new();

        /// <summary>Source touch-specific timing settings.</summary>
        private readonly TouchEffectDisplayer _touch = new();

        /// <summary>Touch holds use the tap controller with touch-specific grade filtering.</summary>
        private readonly TouchHoldEffectDisplayer _touchHold = new();

        /// <summary>Whether tap feedback uses the original classic presentation.</summary>
        private readonly bool _isClassic = MajEnv.UserSettings.Judge.Mode == JudgeModeOption.Classic;

        /// <summary>Optional highlight texture chosen by the original break renderer.</summary>
        private readonly Texture2D? _shine = new JudgeTextDisplayer().GetShine();

        /// <summary>Distance from the source touch effect to its text.</summary>
        private readonly float _touchOffset;

        /// <summary>Judgments still on screen, independent of the note loading window.</summary>
        private readonly List<(float Time, int Slot, Vector2 Center, float Angle, Texture2D? Sprite, Texture2D? Timing,
            Vector2 TimingPoint, float Rate, Vector4[] Frames)> _visible = new();

        /// <summary>Slide results from the farthest to the nearest, advanced by their own updater.</summary>
        private readonly List<(SlideOK Display, float Rate, Vector4[] Frames)> _slides = new();

        /// <summary>First slot of the touch hold displayers, after the eight buttons.</summary>
        private const int FirstTouchHoldSlot = 8;

        /// <summary>First slot of the touch displayers, whose stars are in front of the hit animations.</summary>
        private const int FirstTouchSlot = FirstTouchHoldSlot + 33;

        /// <summary>Binds original animation samples to the current skin's judgment controllers.</summary>
        /// <param name="field">The converted Unity Notes transform.</param>
        /// <param name="pool">Source hold effects for the active chart.</param>
        internal JudgmentEffects(Playfield field, NoteEffectPool pool)
        {
            Pool = pool;
            _touchOffset = field.GetMeta("touch_offset").AsSingle();
            foreach (var name in new[] { "judge", "judge_break", "slide", "slide_break", "slide_classic" })
            {
                var rate = field.GetMeta(name + "_rate").AsSingle();
                _clips[name] = (rate, field.GetMeta(name + "_frames").AsVector4Array());
            }
            var library = GD.Load<Resource>("res://Prefabs/Game/HitClips.tres");
            foreach (var key in library.GetMeta("clips").AsStringArray())
            {
                _hits.Add(key, new HitClip(library, key));
            }
            _hold = _hits["Hold_Effect"];
        }

        /// <summary>Resets the hit animation independently of judgment and timing text.</summary>
        /// <param name="slot">Zero-based effect position.</param>
        internal void ResetHit(int slot)
        {
            for (var i = 0; i < _active.Count; i++)
            {
                if (_active[i].Slot == slot)
                {
                    _active.RemoveAt(i);
                    break;
                }
            }
        }

        /// <summary>Advances the animations started by the source displayers.</summary>
        /// <param name="delta">Elapsed scaled frame time in seconds.</param>
        internal void Advance(float delta)
        {
            _time += delta;
        }

        /// <summary>Restarts the single source firework at a completed touch.</summary>
        /// <param name="position">World position of the note.</param>
        internal void PlayFirework(in Vector3 position)
        {
            _firework = (_time, new Transform2D(0, new Vector2(position.X, -position.Y)), _hits["fire"]);
            if (OS.IsStdOutVerbose())
            {
                GD.Print(FormattableString.Invariant($"[Firework] {position.X:F2} {position.Y:F2}"));
            }
        }

        /// <summary>Starts the original display for a note that has already been scored.</summary>
        /// <param name="note">The completed chart object.</param>
        internal void Show(PlayableNote note)
        {
            var result = note.Result();
            var grade = result.Grade;
            var criticalBreak = note.Source.IsBreak && grade == JudgeGrade.Perfect;
            if (note.Slide is SlidePlayback slide)
            {
                if (slide.Result is not { State: NoteStatus.Running } display)
                {
                    return;
                }
                var animation = display.IsBreak ? "slide_break" : "slide";
                if (display.IsClassic)
                {
                    animation = "slide_classic";
                }
                var clip = _clips[animation];
                var place = _slides.Count;
                while (place > 0 && _slides[place - 1].Display.Order > display.Order)
                {
                    place--;
                }
                _slides.Insert(place, (display, clip.Rate, clip.Frames));
                Report(note, display.Texture, null);
                return;
            }

            var position = NoteHelper.GetTouchAreaPosition(note.SensorPos);
            var center = new Vector2(position.X, -position.Y);
            var direction = center.IsZeroApprox() ? Vector2.Up : center.Normalized();
            var slot = (int)note.SensorPos;
            var anchor = center;
            string? hit;
            Texture2D? label;
            Texture2D? timing;
            var spacing = 0.66f;
            if (note.Button.HasValue)
            {
                var radius = (float)SlideGeo.MainRadius - (2 - MajEnv.UserSettings.Judge.OuterJudgeDistance);
                center = direction * radius;
                anchor = direction * (float)SlideGeo.MainRadius;
                _tap.Play(result);
                hit = _tap.Clip;
                label = _tap.Label;
                timing = _tap.Timing;
            }
            else if (note.Source.Type == SimaiNoteType.TouchHold)
            {
                center -= direction * (2 - MajEnv.UserSettings.Judge.InnerJudgeDistance);
                slot += FirstTouchHoldSlot;
                _touchHold.Play(result);
                hit = _touchHold.Clip;
                label = _touchHold.Label;
                timing = _touchHold.Timing;
            }
            else
            {
                center += direction * (_touchOffset * (2 - MajEnv.UserSettings.Judge.InnerJudgeDistance));
                slot += FirstTouchSlot;
                spacing = 0.56f;
                _touch.Play(result);
                hit = _touch.Clip;
                label = _touch.Label;
                timing = _touch.Timing;
            }
            if (hit != null)
            {
                var transform = new Transform2D(Vector2.Up.AngleTo(direction), anchor);
                if (note.Button.HasValue && _isClassic)
                {
                    transform = transform.ScaledLocal(Vector2.One * 1.4f);
                }
                ResetHit(slot);
                _active.Add((_time, slot, transform, _hits[hit]));
                if (OS.IsStdOutVerbose())
                {
                    GD.Print($"[HitClip] {note.SensorPos} {hit}");
                }
            }
            // The Unity effect pool reuses one text displayer per lane and sensor family.
            for (var i = 0; i < _visible.Count; i++)
            {
                if (_visible[i].Slot == slot)
                {
                    _visible.RemoveAt(i);
                    break;
                }
            }
            Report(note, label, timing);
            if (label == null && timing == null)
            {
                return;
            }
            var timingPoint = label == null ? center : center - direction * spacing;
            var text = _clips[criticalBreak ? "judge_break" : "judge"];
            _visible.Add((_time, slot, center, Vector2.Up.AngleTo(direction),
                label, timing, timingPoint, text.Rate, text.Frames));
        }

        /// <summary>Reports the source skin selections when frame diagnostics are explicitly enabled.</summary>
        /// <param name="note">The completed note.</param>
        /// <param name="label">Chosen grade texture.</param>
        /// <param name="timing">Chosen timing marker.</param>
        private static void Report(PlayableNote note, Texture2D? label, Texture2D? timing)
        {
            if (OS.IsStdOutVerbose())
            {
                GD.Print($"[JudgeSprite] {note.Source.Type} {note.Grade} {label?.ResourceName ?? "-"} {timing?.ResourceName ?? "-"}");
            }
        }

        /// <summary>Draws one material layer of the active firework.</summary>
        /// <param name="layer">Converted Firework node or its color ball layer.</param>
        /// <param name="pixelsPerUnit">Mapping from world units to the note pool.</param>
        /// <param name="radial">Whether to draw the Hanabi sprite instead of the color balls.</param>
        internal void DrawFirework(CanvasItem layer, float pixelsPerUnit, bool radial)
        {
            if (_firework is { } item)
            {
                var pose = item.Pose.Scaled(Vector2.One * pixelsPerUnit);
                if (!item.Clip.Draw(layer, _time - item.Time, pose, radial))
                {
                    _firework = null;
                }
            }
        }

        /// <summary>Samples the slide result clips below the tap lines and notes.</summary>
        /// <param name="layer">Canvas layer of the source SlideOK group.</param>
        /// <param name="pixelsPerUnit">Pixel density of the default skin sprites.</param>
        internal void DrawSlideResults(CanvasItem layer, float pixelsPerUnit)
        {
            _slides.RemoveAll(s_ended);
            foreach (var (display, rate, frames) in _slides)
            {
                var index = Math.Max(0, (int)(display.Elapsed * rate));
                if (index >= frames.Length || display.Texture is not { } texture)
                {
                    continue;
                }
                var sample = frames[index];
                layer.DrawSetTransform(display.Position * pixelsPerUnit, display.Angle, Vector2.One * sample.X);
                layer.DrawTexture(texture, -texture.GetSize() / 2, new Color(sample.W, sample.W, sample.W, sample.Y));
            }
        }

        /// <summary>Selects results whose source displayer has finished.</summary>
        private static readonly Predicate<(SlideOK Display, float Rate, Vector4[] Frames)> s_ended =
            static item => item.Display.State == NoteStatus.End;

        /// <summary>Samples the original clips during the Godot canvas draw callback.</summary>
        /// <param name="field">The canvas item issuing the draw commands.</param>
        /// <param name="pixelsPerUnit">Pixel density of the default skin sprites.</param>
        internal void Draw(CanvasItem field, float pixelsPerUnit)
        {
            var units = Vector2.One * pixelsPerUnit;
            var elapsed = (float)(MajTimeline.UnscaledTime.TotalSeconds % _hold.Duration);
#if TOOLS
            var visible = 0;
#endif
            foreach (var effect in Pool.Holding)
            {
                if (effect.Active)
                {
                    var origin = new Vector2(effect.Position.X, -effect.Position.Y);
                    var pose = new Transform2D(0, origin).Scaled(units);
                    _hold.Draw(field, elapsed, pose, false, effect.Tint);
#if TOOLS
                    visible++;
#endif
                }
            }
#if TOOLS
            if (_visibleHolds != visible)
            {
                _visibleHolds = visible;
                if (OS.IsStdOutVerbose())
                {
                    GD.Print($"[HoldClip] {_hold.Name} {visible}");
                }
            }
#endif
            for (var i = _visible.Count - 1; i >= 0; i--)
            {
                var effect = _visible[i];
                var index = Math.Max(0, (int)((_time - effect.Time) * effect.Rate));
                if (index >= effect.Frames.Length)
                {
                    _visible.RemoveAt(i);
                    continue;
                }
                var sample = effect.Frames[index];
                field.DrawSetTransform(effect.Center * pixelsPerUnit, effect.Angle, Vector2.One * sample.X);
                var tint = new Color(sample.W, sample.W, sample.W, sample.Y);
                if (effect.Sprite != null)
                {
                    field.DrawTexture(effect.Sprite, -effect.Sprite.GetSize() / 2, tint);
                    if (sample.Z > 0 && _shine != null)
                    {
                        field.DrawTexture(_shine, -_shine.GetSize() / 2, new Color(1, 1, 1, sample.Z));
                    }
                }
                if (effect.Timing != null)
                {
                    var timing = effect.Timing;
                    field.DrawSetTransform(effect.TimingPoint * pixelsPerUnit, effect.Angle, Vector2.One * sample.X);
                    field.DrawTexture(timing, -timing.GetSize() / 2, tint);
                }
            }
            DrawHits(field, units, false);
            DrawHits(field, units, true);
        }

        /// <summary>Samples the hit animations of the ring or touch displayers.</summary>
        /// <param name="field">The canvas item issuing the draw commands.</param>
        /// <param name="units">Mapping from world units to the note pool.</param>
        /// <param name="touch">Whether to draw the touch stars instead of the ring and touch hold hits.</param>
        private void DrawHits(CanvasItem field, Vector2 units, bool touch)
        {
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var hit = _active[i];
                if (hit.Slot >= FirstTouchSlot != touch)
                {
                    continue;
                }
                var pose = hit.Pose.Scaled(units);
                if (!hit.Clip.Draw(field, _time - hit.Time, pose, false))
                {
                    _active.RemoveAt(i);
                }
            }
        }
    }
}
