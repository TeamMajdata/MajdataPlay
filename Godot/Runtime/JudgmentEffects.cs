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
        private readonly List<(float Time, int Slot, int Order, Vector2 Center, float Angle,
            Texture2D? Sprite, Texture2D? Timing, Vector2 TimingPoint, float Rate, Vector4[] Frames, SlideOK? Slide)> _visible = new();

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

        /// <summary>Starts the original display for a note that has already been scored.</summary>
        /// <param name="note">The completed chart object.</param>
        /// <param name="time">Its completion time from the mixer.</param>
        internal void Show(PlayableNote note, float time)
        {
            var result = note.Result();
            var grade = result.Grade;
            if (note.Source.IsMine && !grade.IsMissOrTooFast())
            {
                return;
            }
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
                var place = 0;
                while (place < _visible.Count && _visible[place].Order > display.Order)
                {
                    place++;
                }
                var point = display.Position;
                _visible.Insert(place, (time, -1, display.Order, point, display.Angle, display.Texture,
                    null, point, clip.Rate, clip.Frames, display));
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
                slot += 8;
                _touchHold.Play(result);
                hit = _touchHold.Clip;
                label = _touchHold.Label;
                timing = _touchHold.Timing;
            }
            else
            {
                center += direction * (_touchOffset * (2 - MajEnv.UserSettings.Judge.InnerJudgeDistance));
                slot += 8 + 33;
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
                _active.Add((time, slot, transform, _hits[hit]));
                if (OS.IsStdOutVerbose())
                {
                    GD.Print($"[HitClip] {note.SensorPos} {hit}");
                }
            }
            if (note.Source.IsHanabi && !result.IsMissOrTooFast)
            {
                _firework = (time, new Transform2D(0, anchor), _hits["fire"]);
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
            _visible.Add((time, slot, int.MinValue, center, Vector2.Up.AngleTo(direction),
                label, timing, timingPoint, text.Rate, text.Frames, null));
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

        /// <summary>Draws the radial part of a firework with the translated Hanabi shader.</summary>
        /// <param name="layer">Converted Firework SpriteRenderer.</param>
        /// <param name="time">Current gameplay clock position.</param>
        /// <param name="pixelsPerUnit">Mapping from world units to the note pool.</param>
        internal void DrawFirework(CanvasItem layer, float time, float pixelsPerUnit)
        {
            if (_firework is { } item)
            {
                var pose = item.Pose.Scaled(Vector2.One * pixelsPerUnit);
                item.Clip.Draw(layer, time - item.Time, pose, true);
            }
        }

        /// <summary>Samples the original clips during the Godot canvas draw callback.</summary>
        /// <param name="field">The canvas item issuing the draw commands.</param>
        /// <param name="time">Current music clock in seconds.</param>
        /// <param name="pixelsPerUnit">Pixel density of the default skin sprites.</param>
        internal void Draw(CanvasItem field, float time, float pixelsPerUnit)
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
            if (_firework is { } fire)
            {
                var pose = fire.Pose.Scaled(units);
                if (!fire.Clip.Draw(field, time - fire.Time, pose, false))
                {
                    _firework = null;
                }
            }
            for (var i = _active.Count - 1; i >= 0; i--)
            {
                var hit = _active[i];
                var pose = hit.Pose.Scaled(units);
                if (!hit.Clip.Draw(field, time - hit.Time, pose, false))
                {
                    _active.RemoveAt(i);
                }
            }
            for (var i = _visible.Count - 1; i >= 0; i--)
            {
                var effect = _visible[i];
                // Resuming an editor preview can rewind by the outstanding audio buffer.
                var effectTime = effect.Slide?.Elapsed ?? (time - effect.Time);
                var index = Math.Max(0, (int)(effectTime * effect.Rate));
                if (effect.Slide?.State == NoteStatus.End || index >= effect.Frames.Length)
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
                    if (sample.Z > 0 && _shine != null && effect.Slot >= 0)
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
        }
    }
}
