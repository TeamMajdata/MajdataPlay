#nullable enable
using Godot;
using MajdataPlay.Scenes.Game;
using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Controllers;
using MajdataPlay.Scenes.Game.Notes.Skins;
using MajdataPlay.Scenes.Game.Parsing;
using MajdataPlay.Scenes.Game.Utils;
using MajdataPlay.Settings;
using MajSimai;
using System;
using System.Collections.Generic;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Draws the active note window in the original pool nodes and source sorting groups.</summary>
    public sealed partial class Playfield : Node2D
    {
        /// <summary>The Unity sprite import scale for the default skin.</summary>
        private const float SpritePixelsPerUnit = 100f;

        /// <summary>Converted radial firework layer with the original effect shader.</summary>
        private Node2D _firework = null!;

        /// <summary>Canvas rotations exported in TouchDrop fan slot order.</summary>
        private float[] _touchAngles = Array.Empty<float>();

        /// <summary>Canvas rotations exported in TouchHoldDrop fan slot order.</summary>
        private float[] _touchHoldAngles = Array.Empty<float>();

        /// <summary>Queues controlling the second and third outlines at each sensor.</summary>
        private MultTouchHandler? _touchHandler;

        /// <summary>Receives the source counter's classic-mode outline requests.</summary>
        internal OutlineLoader Outline { get; private set; } = null!;

        /// <summary>Gets the original judgment animations for the current song.</summary>
        internal JudgmentEffects? Effects { get; private set; }

        /// <summary>Ordered notes owned by the active round.</summary>
        private IReadOnlyList<PlayableNote> _notes = Array.Empty<PlayableNote>();

        /// <summary>Original Unity skin assignments resolved by CustomSkin.</summary>
        private CustomSkin _skin = null!;

        /// <summary>Effective modifiers including any course overrides.</summary>
        private GameModInfo _mods;

        /// <summary>Guide views activated by the shared each-line pool.</summary>
        private IReadOnlyList<EachLineDrop> _guides = Array.Empty<EachLineDrop>();

        /// <summary>Current music time, in seconds.</summary>
        private float _seconds;

        /// <summary>Current position of the judgment animations, in seconds.</summary>
        private float _effectSeconds;

        /// <summary>Original pool nodes in draw dispatch order.</summary>
        private Node2D[] _layers = Array.Empty<Node2D>();

        /// <summary>Source tap-line layer.</summary>
        private Node2D _lines = null!;

        /// <summary>Source simultaneous-note line layer.</summary>
        private Node2D _each = null!;

        /// <summary>Source tap and head sprite layer.</summary>
        private Node2D _taps = null!;

        /// <summary>Source sliced hold layer.</summary>
        private Node2D _holds = null!;

        /// <summary>Source touch hold progress layer.</summary>
        private Node2D _borders = null!;

        /// <summary>Source touch fan and point layer.</summary>
        private Node2D _touches = null!;

        /// <summary>Binds drawing to the pool hierarchy imported from Unity.</summary>
        public override void _Ready()
        {
            var scene = GetParent();
            Outline = new OutlineLoader(scene.GetNode("Outline"), SpritePixelsPerUnit);
            var path = scene is GameScene or SlideTestScene ? "Effects/NoteEffects/FireworkEffect/Firework" : "FireworkEffect/Firework";
            _firework = scene.GetNode<Node2D>(path);
            _firework.Draw += DrawFirework;
            _lines = GetNode<Node2D>("TapLines");
            _each = GetNode<Node2D>("EachLines");
            _taps = GetNode<Node2D>("TapPool");
            _holds = GetNode<Node2D>("HoldPool");
            _borders = GetNode<Node2D>("TouchHoldPool");
            _touches = GetNode<Node2D>("TouchPool");
            _layers = new[] { _lines, _each, _taps, _holds, _borders, _touches };
            _lines.Draw += DrawGuides;
            _each.Draw += DrawEachLines;
            _taps.Draw += DrawTaps;
            _holds.Draw += DrawHolds;
            _borders.Draw += DrawBorders;
            _touches.Draw += DrawTouches;
            // Touch points and slide tracks use the same source material without the ring mask.
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Runtime/NoteMask.gdshader") };
            _touches.UseParentMaterial = true;
            _borders.Material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://Runtime/TouchHoldMask.gdshader")
            };
        }

        /// <summary>Binds the loaded skin and converted playfield geometry to a prepared song.</summary>
        /// <param name="notes">The active song's notes in timing order.</param>
        /// <param name="guides">The original active simultaneous-note guide bindings.</param>
        /// <param name="mods">The game's effective modifiers.</param>
        /// <param name="effects">Original displayers for the current chart.</param>
        /// <param name="touchHandler">Source sensor border queues for this chart.</param>
        internal void Bind(IReadOnlyList<PlayableNote> notes, IReadOnlyList<EachLineDrop> guides,
            in GameModInfo mods, NoteEffectPool effects, MultTouchHandler touchHandler)
        {
            RefreshLayout();
            _touchHandler = touchHandler;
            _touchAngles = GetMeta("touch_fan_angles").AsFloat32Array();
            _touchHoldAngles = GetMeta("touch_hold_fan_angles").AsFloat32Array();
            _mods = mods;
            ApplyMask();
            _skin = MajInstances.SkinManager.SelectedSkin;
            Outline.Start();
            Effects = new JudgmentEffects(this, effects);
            if (PlayerSession.Instance.NoteEffects is { } controller)
            {
                controller.HoldEffects = effects;
                controller.Judgments = Effects;
            }
            _guides = guides;
            _notes = notes;
        }

        /// <summary>Moves the imported note pool and mask together when display settings change.</summary>
        internal void RefreshLayout()
        {
            var session = PlayerSession.Instance;
            Position = session.Display.GetCenter();
            Scale = Vector2.One * (session.PixelsPerUnit / SpritePixelsPerUnit);
            _firework.Transform = Transform;
            if (_taps.Material is ShaderMaterial)
            {
                ApplyMask();
            }
        }

        /// <summary>Applies the Unity SpriteMask alpha test only to layers marked VisibleOutsideMask.</summary>
        private void ApplyMask()
        {
            var mask = GetParent().GetNodeOrNull<Node3D>("NoteMask");
            var key = _mods.NoteMask switch
            {
                "Outer" => "mask_A",
                "Inner" => "mask_B",
                _ => null
            };
            ShaderMaterial? material = null;
            if (mask != null && key != null && mask.HasMeta(key))
            {
                var texture = mask.GetMeta(key).As<Texture2D>();
                var units = mask.GetMeta(key + "_pixels").AsSingle();
                material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Runtime/NoteMask.gdshader") };
                material.SetShaderParameter("use_mask", true);
                material.SetShaderParameter("mask_texture", texture);
                material.SetShaderParameter("alpha_cutoff", mask.GetMeta("alpha_cutoff").AsSingle());
                material.SetShaderParameter("alpha_source", mask.GetMeta(key + "_alpha_source").AsInt32());
                material.SetShaderParameter("mask_origin", GlobalPosition);
                material.SetShaderParameter("mask_size", texture.GetSize() * PlayerSession.Instance.PixelsPerUnit / units);
            }
            _lines.Material = material;
            _each.Material = material;
            _taps.Material = material ?? Material;
            _holds.Material = material ?? Material;
        }

        /// <summary>Sets the active window for the next Godot draw pass.</summary>
        /// <param name="seconds">The sampled chart clock.</param>
        /// <param name="effectSeconds">The clock of the judgment animations, or null when they follow the chart.</param>
        internal void Display(float seconds, float? effectSeconds = null)
        {
            _seconds = seconds;
            _effectSeconds = effectSeconds ?? seconds;
            _firework.QueueRedraw();
            QueueRedraw();
            foreach (var layer in _layers)
            {
                layer.QueueRedraw();
            }
        }

        /// <summary>Releases the previous window before the editor transport loads another song.</summary>
        internal void Unbind()
        {
            _touchHandler = null;
            _notes = Array.Empty<PlayableNote>();
            if (PlayerSession.Instance.NoteEffects is { } controller && controller.Judgments == Effects)
            {
                controller.HoldEffects = null;
                controller.Judgments = null;
            }
            Effects = null;
            _guides = Array.Empty<EachLineDrop>();
            Display(0);
        }

        /// <summary>Draws the playfield outline and slide tracks below the note pool layers.</summary>
        public override void _Draw()
        {
            if (Effects == null)
            {
                return;
            }
            Stamp(this, _skin.Outline, Vector2.Zero, tint: Outline.RingColor);
            Outline.Draw(this);
            var classic = MajEnv.UserSettings.Judge.SlideSortOrder == JudgeModeOption.Classic;
            for (var i = 0; i < _notes.Count; i++)
            {
                var note = _notes[classic ? i : _notes.Count - 1 - i];
                if (!note.Finished && note.Slide is SlidePlayback slide)
                {
                    DrawSlide(slide);
                }
            }
        }

        /// <summary>Projects the Unity playfield plane onto the centered canvas.</summary>
        /// <param name="point">Position in source world units.</param>
        /// <returns>The corresponding two-dimensional pixel location.</returns>
        private static Vector2 Project(Vector3 point)
        {
            return new Vector2(point.X, -point.Y) * SpritePixelsPerUnit;
        }

        /// <summary>Draws a centered Unity skin sprite in the requested Godot canvas layer.</summary>
        /// <param name="layer">The original note pool's drawing node.</param>
        /// <param name="texture">The skin region, if the skin defines it.</param>
        /// <param name="point">Projected center relative to the playfield.</param>
        /// <param name="angle">Rotation in radians.</param>
        /// <param name="scale">Uniform scale from the source animation.</param>
        /// <param name="tint">The source renderer color, including fade or EX color.</param>
        private static void Stamp(CanvasItem layer, Texture2D? texture, Vector2 point,
                                  float angle = 0, float scale = 1, Color? tint = null)
        {
            if (texture == null || scale <= 0)
            {
                return;
            }
            layer.DrawSetTransform(point, angle, Vector2.One * scale);
            layer.DrawTexture(texture, -texture.GetSize() / 2, tint);
        }

        /// <summary>Gets the original rotation around a one-based lane.</summary>
        /// <param name="lane">Mapped lane between one and eight.</param>
        /// <returns>Clockwise angle from the top of the cabinet.</returns>
        internal static float Angle(int lane)
        {
            return (lane - 0.5f) * Mathf.Pi / 4;
        }

        /// <summary>Draws source guide strips using the mapped lane and TapDrop visibility threshold.</summary>
        private void DrawGuides()
        {
            for (var i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                var line = note.Guide;
                if (line.enabled)
                {
                    Stamp(_lines, line.sprite, Vector2.Zero, Angle(note.Lane), line.localScale.X);
                }
            }
        }

        /// <summary>Draws only the guides enabled by the original each-line state machine.</summary>
        private void DrawEachLines()
        {
            for (var i = _guides.Count - 1; i >= 0; i--)
            {
                var line = _guides[i];
                if (line.RendererState == RendererStatus.On)
                {
                    Stamp(_each, line.Sprite, Vector2.Zero, line.Angle, line.Scale);
                }
            }
        }

        /// <summary>Draws tap, star and EX variants at the original animation scale.</summary>
        private void DrawTaps()
        {
            for (var i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                if (note.Finished || note.Source.Type != SimaiNoteType.Tap)
                {
                    continue;
                }
                var body = note.Body;
                if (!body.enabled)
                {
                    continue;
                }
                var point = Project(body.localPosition);
                var angle = Angle(note.Lane) - Mathf.DegToRad(note.Spin);
                Stamp(_taps, body.sprite, point, angle, body.localScale.X, body.CanvasColor);
                if (note.Overlay.enabled)
                {
                    Stamp(_taps, note.Overlay.sprite, point, angle, body.localScale.X, note.Overlay.color);
                }
            }
        }

        /// <summary>Draws stretched hold bodies with the endpoints and EX overlays from HoldDrop.</summary>
        private void DrawHolds()
        {
            for (var i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                if (note.Finished || note.Source.Type != SimaiNoteType.Hold)
                {
                    continue;
                }
                var body = note.Body;
                if (!body.enabled)
                {
                    continue;
                }
                var point = Project(body.localPosition);
                var scale = body.localScale.X;
                var angle = Angle(note.Lane);
                _holds.DrawSetTransform(point, angle, Vector2.One * scale);
                DrawSliced(body.sprite, body.size * SpritePixelsPerUnit, body.CanvasColor);
                if (note.Overlay.enabled)
                {
                    DrawSliced(note.Overlay.sprite, note.Overlay.size * SpritePixelsPerUnit, note.Overlay.color);
                }
                if (note.End.enabled)
                {
                    var offset = Project(note.End.localPosition).Rotated(angle) * scale;
                    Stamp(_holds, note.End.sprite, point + offset, angle, scale);
                }
            }
        }

        /// <summary>Preserves the original sprite end caps while stretching only the hold's middle strip.</summary>
        /// <param name="sprite">Selected hold region.</param>
        /// <param name="size">The source renderer's requested size in pixels.</param>
        /// <param name="tint">The original normal or EX color.</param>
        private void DrawSliced(Texture2D? sprite, Vector2 size, Color tint)
        {
            if (sprite == null)
            {
                return;
            }
            var original = sprite.GetSize();
            var border = sprite.GetMeta("sprite_border", Vector4.Zero).AsVector4();
            var top = Math.Min(border.W, Math.Min(size.Y, original.Y) / 2);
            var bottom = Math.Min(border.Y, Math.Min(size.Y, original.Y) / 2);
            var origin = -size / 2;
            _holds.DrawTextureRectRegion(sprite, new Rect2(origin, new Vector2(size.X, top)),
                new Rect2(0, 0, original.X, top), tint);
            _holds.DrawTextureRectRegion(sprite, new Rect2(origin.X, origin.Y + top, size.X, size.Y - top - bottom),
                new Rect2(0, top, original.X, original.Y - top - bottom), tint);
            _holds.DrawTextureRectRegion(sprite, new Rect2(origin.X, size.Y / 2 - bottom, size.X, bottom),
                new Rect2(0, original.Y - bottom, original.X, bottom), tint);
        }

        /// <summary>Drives the converted radial shader from the original hold duration.</summary>
        private void DrawBorders()
        {
            for (var i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                if (note.Source.Type != SimaiNoteType.TouchHold || !note.End.enabled)
                {
                    continue;
                }
                var tint = new Color(1, 1, 1, note.Progress);
                Stamp(_borders, note.End.sprite, Project(note.Body.localPosition), 0, note.Body.localScale.X, tint);
            }
        }

        /// <summary>Draws the separate material on the original firework node.</summary>
        private void DrawFirework()
        {
            Effects?.DrawFirework(_firework, _effectSeconds, SpritePixelsPerUnit);
        }

        /// <summary>Draws all touch heads and composites the judgment effects above the active playfield.</summary>
        private void DrawTouches()
        {
            if (Effects == null)
            {
                return;
            }
            for (var i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                if (note.Fans.Length != 0 && note.Body.enabled)
                {
                    DrawTouch(note);
                }
            }
            if (_touchHandler != null)
            {
                foreach (var border in _touchHandler.Borders)
                {
                    if (border.Two.enabled)
                    {
                        Stamp(_touches, border.Two.sprite, Project(border.Position), 0, border.Scale);
                    }
                    if (border.Three.enabled)
                    {
                        Stamp(_touches, border.Three.sprite, Project(border.Position), 0, border.Scale);
                    }
                }
            }
            Effects.Draw(_touches, _effectSeconds, SpritePixelsPerUnit);
        }

        /// <summary>Applies the source fan positions, sprite colors and serialized prefab rotations.</summary>
        /// <param name="note">Active touch point in the converted pool.</param>
        private void DrawTouch(PlayableNote note)
        {
            var center = Project(note.Body.localPosition);
            var scale = note.Body.localScale.X;
            var hold = note.Source.Type == SimaiNoteType.TouchHold;
            var angles = hold ? _touchHoldAngles : _touchAngles;
            for (var i = note.Fans.Length - 1; i >= 0; i--)
            {
                var fan = note.Fans[i];
                if (fan.enabled)
                {
                    var point = center + Project(fan.localPosition) * scale;
                    Stamp(_touches, fan.sprite, point, angles[i], scale, fan.CanvasColor);
                }
            }
            Stamp(_touches, note.Body.sprite, center, 0, scale);
            if (!hold && note.End.enabled)
            {
                Stamp(_touches, note.End.sprite, center, 0, scale);
            }
        }

        /// <summary>Draws the translated arrow poses and interpolates the source guide star.</summary>
        /// <param name="slide">The slide's remaining geometry and judge queue.</param>
        private void DrawSlide(SlidePlayback slide)
        {
            if (!_mods.SlideNoTrack)
            {
                DrawArrows(slide);
            }
            if (_mods.SlideNoHead || !slide.Star.enabled || slide.StarAlpha <= 0)
            {
                return;
            }
            var progress = slide.Progress;
            var tint = slide.Star.CanvasColor;
            tint.A = slide.StarAlpha;
            var scale = slide.StarScale;
            var star = slide.Star.sprite;
            if (slide.Behaviour is WifiDrop wifi)
            {
                for (var indexInLayer = 0; indexInLayer < 3; indexInLayer++)
                {
                    var branch = indexInLayer;
                    if (wifi.IsClassic && branch > 0)
                    {
                        // The middle star is sorted above the two outer stars in Classic mode.
                        branch = 3 - branch;
                    }
                    var degrees = 22.5f * (8 + branch + 2 * (wifi.StartPos - 1));
                    var point = Project(wifi.GetPosition(branch, progress));
                    Stamp(this, star, point, Mathf.DegToRad(degrees), scale, tint);
                }
                return;
            }
            Stamp(this, star, Project(slide.Star.localPosition), slide.Star.CanvasAngle, scale, tint);
        }

        /// <summary>Draws original bar sprites using the resolved prefab or slide code transforms.</summary>
        /// <param name="slide">Current track and per-arrow state.</param>
        private void DrawArrows(SlidePlayback slide)
        {
            var bars = slide.Bars.AsSpan();
            for (var i = bars.Length - 1; i >= 0; i--)
            {
                var bar = bars[i];
                if (!bar.enabled || bar.sprite == null)
                {
                    continue;
                }
                var scale = new Vector2(bar.localScale.X, bar.localScale.Y);
                DrawSetTransform(Project(bar.localPosition), bar.CanvasAngle, scale);
                DrawTexture(bar.sprite, -bar.sprite.GetSize() / 2, bar.CanvasColor);
            }
        }
    }
}
