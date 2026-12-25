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
        private const float SourcePixelsPerUnit = 100f;

        /// <summary>Gets the density of the packed sprites, reduced with the atlas to keep their world size.</summary>
        private float SpritePixelsPerUnit => SourcePixelsPerUnit * _skinScale;

        /// <summary>Size of the packed skin sprites relative to their source images.</summary>
        private float _skinScale = 1f;

        /// <summary>Converted radial firework layer with the original effect shader.</summary>
        private Node2D _firework = null!;

        /// <summary>The firework's color balls, which use the default sprite material.</summary>
        private Node2D _balls = null!;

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

        /// <summary>Every canvas layer redrawn with the chart window.</summary>
        private Node2D[] _layers = Array.Empty<Node2D>();

        /// <summary>Slide paths from the farthest to the nearest.</summary>
        private readonly DepthQueue<PlayableNote> _slideQueue = new();

        /// <summary>Taps, slide heads and holds sharing the original sort order counter.</summary>
        private readonly DepthQueue<PlayableNote> _ringQueue = new();

        /// <summary>Touch hold progress rings ordered by their own renderer depth.</summary>
        private readonly DepthQueue<PlayableNote> _borderQueue = new();

        /// <summary>Touch and touch hold heads.</summary>
        private readonly DepthQueue<PlayableNote> _touchQueue = new();

        /// <summary>Slide bars behind every star.</summary>
        private Node2D _tracks = null!;

        /// <summary>Stars moving along the slide paths.</summary>
        private Node2D _stars = null!;

        /// <summary>Slide judgment results, below the tap lines and notes.</summary>
        private Node2D _slideResults = null!;

        /// <summary>Hold particles, judgment text and hit animations.</summary>
        private Node2D _judgments = null!;

        /// <summary>Outlines for stacked touches in front of all effects.</summary>
        private Node2D _stacked = null!;

        /// <summary>Source tap-line layer.</summary>
        private Node2D _lines = null!;

        /// <summary>Source simultaneous-note line layer.</summary>
        private Node2D _each = null!;

        /// <summary>Source tap, slide head and hold sprite layer.</summary>
        private Node2D _taps = null!;

        /// <summary>Source touch hold progress layer.</summary>
        private Node2D _borders = null!;

        /// <summary>Source touch fan and point layer.</summary>
        private Node2D _touches = null!;

        /// <summary>Binds drawing to the pool hierarchy imported from Unity.</summary>
        public override void _Ready()
        {
            var scene = GetParent();
            Outline = new OutlineLoader(scene.GetNode("Outline"));
            var path = scene is GameScene or SlideTestScene ? "Effects/NoteEffects/FireworkEffect/Firework" : "FireworkEffect/Firework";
            _firework = scene.GetNode<Node2D>(path);
            _firework.Draw += DrawFirework;
            _firework.ZIndex = FieldDepth.Firework;
            _balls = AddLayer(_firework, "ColorBalls", 0, DrawColorBalls);
            _tracks = AddLayer(this, "SlideTracks", FieldDepth.Slides, DrawTracks);
            _stars = AddLayer(this, "SlideStars", FieldDepth.Slides, DrawStars);
            _slideResults = AddLayer(this, "SlideResults", FieldDepth.Slides, DrawSlideResults);
            _judgments = AddLayer(this, "Judgments", FieldDepth.Judgment, DrawJudgments);
            _stacked = AddLayer(this, "TouchBorders", FieldDepth.TouchBorder, DrawStackedTouches);
            _lines = GetNode<Node2D>("TapLines");
            _each = GetNode<Node2D>("EachLines");
            _taps = GetNode<Node2D>("TapPool");
            _borders = GetNode<Node2D>("TouchHoldPool");
            _touches = GetNode<Node2D>("TouchPool");
            // Each lines share the tap line group but have a higher sort order.
            MoveChild(_lines, _each.GetIndex());
            // Unity samples the full mipmap chain of the skin atlas and the effect sprites. The layers inherit this filter.
            TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            _firework.TextureFilter = TextureFilterEnum.LinearWithMipmaps;
            _layers = new[]
            {
                _firework, _balls, this, _tracks, _stars, _slideResults, _lines, _each, _taps, _borders, _touches,
                _judgments, _stacked
            };
            _lines.Draw += DrawGuides;
            _each.Draw += DrawEachLines;
            _taps.Draw += DrawRing;
            _borders.Draw += DrawBorders;
            _touches.Draw += DrawTouches;
            // Touch points and slide tracks use the same source material without the ring mask.
            Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://Runtime/NoteMask.gdshader") };
            _touches.UseParentMaterial = true;
            _tracks.UseParentMaterial = true;
            _stars.UseParentMaterial = true;
            _borders.Material = new ShaderMaterial
            {
                Shader = GD.Load<Shader>("res://Runtime/TouchHoldMask.gdshader")
            };
        }

        /// <summary>Creates a canvas layer for sprites whose Unity parent only exists in the 3D hierarchy.</summary>
        /// <param name="parent">Node supplying the canvas transform.</param>
        /// <param name="name">Name shown in the scene tree.</param>
        /// <param name="depth">Layer relative to the parent.</param>
        /// <param name="draw">Callback issuing the draw commands.</param>
        /// <returns>The new layer.</returns>
        private static Node2D AddLayer(Node2D parent, string name, int depth, Action draw)
        {
            var layer = new Node2D { Name = name, ZIndex = depth };
            layer.Draw += draw;
            parent.AddChild(layer);
            return layer;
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
            _skin = MajInstances.SkinManager.SelectedSkin;
            _skinScale = _skin.Atlas?.Scale ?? 1f;
            RefreshLayout();
            _touchHandler = touchHandler;
            _touchAngles = GetMeta("touch_fan_angles").AsFloat32Array();
            _touchHoldAngles = GetMeta("touch_hold_fan_angles").AsFloat32Array();
            _mods = mods;
            ApplyMask();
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
        }

        /// <summary>Sets the active window for the next Godot draw pass and advances the running effects.</summary>
        internal void Display()
        {
            Effects?.Advance(MajTimeline.DeltaTime);
            SortNotes();
            foreach (var layer in _layers)
            {
                layer.QueueRedraw();
            }
        }

        /// <summary>Arranges the visible notes by their original depth.</summary>
        private void SortNotes()
        {
            _slideQueue.Clear();
            _ringQueue.Clear();
            _borderQueue.Clear();
            _touchQueue.Clear();
            for (var i = _notes.Count - 1; i >= 0; i--)
            {
                var note = _notes[i];
                if (note.Slide is SlidePlayback slide)
                {
                    if (!note.Finished && slide.Bars.Count != 0)
                    {
                        _slideQueue.Add(note, slide.Bars[0].Depth);
                    }
                }
                else if (note.Fans.Length != 0)
                {
                    if (note.Body.enabled)
                    {
                        _touchQueue.Add(note, note.Body.Depth);
                    }
                    if (note.Source.Type == SimaiNoteType.TouchHold && note.End.enabled)
                    {
                        _borderQueue.Add(note, note.End.Depth);
                    }
                }
                else if (!note.Finished && note.Body.enabled)
                {
                    _ringQueue.Add(note, note.Body.Depth);
                }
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
            Display();
        }

        /// <summary>Draws the playfield outline behind the firework and all notes.</summary>
        public override void _Draw()
        {
            if (Effects == null)
            {
                return;
            }
            Stamp(this, _skin.Outline, Vector2.Zero, tint: Outline.RingColor);
            Outline.Draw(this, SpritePixelsPerUnit);
        }

        /// <summary>Projects the Unity playfield plane onto the centered canvas.</summary>
        /// <param name="point">Position in source world units.</param>
        /// <returns>The corresponding two-dimensional pixel location.</returns>
        private Vector2 Project(Vector3 point)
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

        /// <summary>Draws taps, slide heads and holds interleaved by their shared sort order.</summary>
        private void DrawRing()
        {
            for (var i = 0; i < _ringQueue.Count; i++)
            {
                var note = _ringQueue[i];
                if (note.Source.Type == SimaiNoteType.Hold)
                {
                    DrawHold(note);
                }
                else
                {
                    DrawTap(note);
                }
            }
        }

        /// <summary>Draws a tap or star below its EX overlay at the original animation scale.</summary>
        /// <param name="note">Visible tap or slide head.</param>
        private void DrawTap(PlayableNote note)
        {
            var body = note.Body;
            var point = Project(body.localPosition);
            var angle = Angle(note.Lane) - Mathf.DegToRad(note.Spin);
            Stamp(_taps, body.sprite, point, angle, body.localScale.X, body.CanvasColor);
            if (note.Overlay.enabled)
            {
                Stamp(_taps, note.Overlay.sprite, point, angle, body.localScale.X, note.Overlay.color);
            }
        }

        /// <summary>Draws the endpoint, stretched body and EX overlay in HoldDrop's sort order.</summary>
        /// <param name="note">Visible hold.</param>
        private void DrawHold(PlayableNote note)
        {
            var body = note.Body;
            var point = Project(body.localPosition);
            var scale = body.localScale.X;
            var angle = Angle(note.Lane);
            if (note.End.enabled)
            {
                var offset = Project(note.End.localPosition).Rotated(angle) * scale;
                Stamp(_taps, note.End.sprite, point + offset, angle, scale);
            }
            _taps.DrawSetTransform(point, angle, Vector2.One * scale);
            DrawSliced(body.sprite, body.size * SpritePixelsPerUnit, body.CanvasColor);
            if (note.Overlay.enabled)
            {
                DrawSliced(note.Overlay.sprite, note.Overlay.size * SpritePixelsPerUnit, note.Overlay.color);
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
            _taps.DrawTextureRectRegion(sprite, new Rect2(origin, new Vector2(size.X, top)),
                new Rect2(0, 0, original.X, top), tint);
            _taps.DrawTextureRectRegion(sprite, new Rect2(origin.X, origin.Y + top, size.X, size.Y - top - bottom),
                new Rect2(0, top, original.X, original.Y - top - bottom), tint);
            _taps.DrawTextureRectRegion(sprite, new Rect2(origin.X, size.Y / 2 - bottom, size.X, bottom),
                new Rect2(0, original.Y - bottom, original.X, bottom), tint);
        }

        /// <summary>Drives the converted radial shader from the original hold duration.</summary>
        private void DrawBorders()
        {
            for (var i = 0; i < _borderQueue.Count; i++)
            {
                var note = _borderQueue[i];
                var tint = new Color(1, 1, 1, note.Progress);
                Stamp(_borders, note.End.sprite, Project(note.Body.localPosition), 0, note.Body.localScale.X, tint);
            }
        }

        /// <summary>Draws the separate material on the original firework node.</summary>
        private void DrawFirework()
        {
            Effects?.DrawFirework(_firework, SpritePixelsPerUnit, true);
        }

        /// <summary>Draws the color balls of the firework in front of its radial sprite.</summary>
        private void DrawColorBalls()
        {
            Effects?.DrawFirework(_balls, SpritePixelsPerUnit, false);
        }

        /// <summary>Draws all touch heads.</summary>
        private void DrawTouches()
        {
            for (var i = 0; i < _touchQueue.Count; i++)
            {
                DrawTouch(_touchQueue[i]);
            }
        }

        /// <summary>Draws the slide results between the stars and the tap lines.</summary>
        private void DrawSlideResults()
        {
            Effects?.DrawSlideResults(_slideResults, SpritePixelsPerUnit);
        }

        /// <summary>Draws the judgment effects in front of the notes.</summary>
        private void DrawJudgments()
        {
            Effects?.Draw(_judgments, SpritePixelsPerUnit);
        }

        /// <summary>Draws the outlines for the second and third touch waiting at a sensor.</summary>
        private void DrawStackedTouches()
        {
            if (_touchHandler == null)
            {
                return;
            }
            foreach (var border in _touchHandler.Borders)
            {
                if (border.Two.enabled)
                {
                    Stamp(_stacked, border.Two.sprite, Project(border.Position), 0, border.Scale);
                }
                if (border.Three.enabled)
                {
                    Stamp(_stacked, border.Three.sprite, Project(border.Position), 0, border.Scale);
                }
            }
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

        /// <summary>Draws every slide track behind the stars.</summary>
        private void DrawTracks()
        {
            if (_mods.SlideNoTrack)
            {
                return;
            }
            for (var i = 0; i < _slideQueue.Count; i++)
            {
                DrawArrows(_slideQueue[i].Slide!);
            }
        }

        /// <summary>Draws the stars, keeping the outer Classic Wi-Fi stars behind all others.</summary>
        private void DrawStars()
        {
            if (_mods.SlideNoHead)
            {
                return;
            }
            for (var i = 0; i < _slideQueue.Count; i++)
            {
                var slide = _slideQueue[i].Slide!;
                if (slide.Behaviour is WifiDrop { IsClassic: true })
                {
                    DrawWifiStar(slide, 0);
                    DrawWifiStar(slide, 2);
                }
            }
            for (var i = 0; i < _slideQueue.Count; i++)
            {
                DrawFrontStars(_slideQueue[i].Slide!);
            }
        }

        /// <summary>Draws the stars with the default sort order of one path.</summary>
        /// <param name="slide">The slide's current star state.</param>
        private void DrawFrontStars(SlidePlayback slide)
        {
            if (slide.Behaviour is WifiDrop wifi)
            {
                if (!wifi.IsClassic)
                {
                    DrawWifiStar(slide, 0);
                    DrawWifiStar(slide, 2);
                }
                DrawWifiStar(slide, 1);
                return;
            }
            var star = slide.Star;
            StampStar(slide, Project(star.localPosition), star.CanvasAngle);
        }

        /// <summary>Interpolates one of the three source Wi-Fi stars.</summary>
        /// <param name="slide">The Wi-Fi slide.</param>
        /// <param name="branch">Index of the original star child.</param>
        private void DrawWifiStar(SlidePlayback slide, int branch)
        {
            var wifi = (WifiDrop)slide.Behaviour;
            var degrees = 22.5f * (8 + branch + 2 * (wifi.StartPos - 1));
            var point = Project(wifi.GetPosition(branch, slide.Progress));
            StampStar(slide, point, Mathf.DegToRad(degrees));
        }

        /// <summary>Draws a visible guide star with its fade and material.</summary>
        /// <param name="slide">Path owning the star renderer state.</param>
        /// <param name="point">Projected star center.</param>
        /// <param name="angle">Canvas rotation in radians.</param>
        private void StampStar(SlidePlayback slide, Vector2 point, float angle)
        {
            if (!slide.Star.enabled || slide.StarAlpha <= 0)
            {
                return;
            }
            var tint = slide.Star.CanvasColor;
            tint.A = slide.StarAlpha;
            Stamp(_stars, slide.Star.sprite, point, angle, slide.StarScale, tint);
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
                _tracks.DrawSetTransform(Project(bar.localPosition), bar.CanvasAngle, scale);
                _tracks.DrawTexture(bar.sprite, -bar.sprite.GetSize() / 2, bar.CanvasColor);
            }
        }
    }
}
