#nullable enable
using Godot;
using MajdataPlay.IO;
using MajdataPlay.Scenes.Game.Utils;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Adapts the original NoteEffectPool feedback instances and their sampled Unity clip.</summary>
    internal sealed class TouchFeedback
    {
        /// <summary>Source feedback parent in the gameplay or editor preview scene.</summary>
        private readonly Node2D _root;

        /// <summary>One reusable sprite per logical touch area, including the merged center.</summary>
        private readonly Sprite2D[] _sprites = new Sprite2D[33];

        /// <summary>Trigger times in the original frame clock.</summary>
        private readonly TimeSpan[] _starts = new TimeSpan[33];

        /// <summary>Scale samples from the source animator.</summary>
        private readonly Vector2[] _scales;

        /// <summary>Color and alpha samples from the source animator.</summary>
        private readonly Color[] _colors;

        /// <summary>Original animation frame rate.</summary>
        private readonly float _rate;

        /// <summary>Original sprite pixels per unit.</summary>
        private readonly float _units;

        /// <summary>Bit field of active feedback slots.</summary>
        private ulong _active;

        /// <summary>Creates the pool from the existing sprite with NoteEffectPool's authored transforms.</summary>
        /// <param name="root">Converted Unity TouchFeedbackEffects parent.</param>
        internal TouchFeedback(Node2D root)
        {
            _root = root;
            root.ZIndex = FieldDepth.Feedback;
            root.TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps;
            _rate = root.GetMeta("feedback_rate").AsSingle();
            _units = root.GetMeta("feedback_units").AsSingle();
            _scales = root.GetMeta("feedback_scales").AsVector2Array();
            _colors = root.GetMeta("feedback_colors").AsColorArray();
            using var sourceTexture = root.GetMeta("feedback_texture");
            var texture = sourceTexture.As<Texture2D>();
            for (var i = 0; i < _sprites.Length; i++)
            {
                var sensor = (SensorArea)i;
                var point = sensor < SensorArea.B1
                    ? NoteHelper.GetTapPosition(i + 1, 4.8f)
                    : NoteHelper.GetTouchAreaPosition(sensor);
                var sprite = new Sprite2D
                {
                    Name = sensor.ToString(),
                    Position = new Vector2(point.X, -point.Y) * _units,
                    Texture = texture,
                    Visible = false
                };
                root.AddChild(sprite);
                _sprites[i] = sprite;
            }
            RefreshLayout();
        }

        /// <summary>Applies the current input plane to the feedback parent.</summary>
        internal void RefreshLayout()
        {
            var session = PlayerSession.Instance;
            _root.Position = session.Display.GetCenter();
            _root.Scale = Vector2.One * (session.PixelsPerUnit / _units);
        }

        /// <summary>Starts the original clip at the selected sensor.</summary>
        /// <param name="area">Logical area passed by the source input filter.</param>
        internal void PlayFeedbackEffect(SensorArea area)
        {
            _active |= 1UL << (int)area;
            _starts[(int)area] = MajTimeline.Time;
        }

        /// <summary>Retires a completed or judged contact.</summary>
        /// <param name="area">Logical area whose feedback must be hidden.</param>
        internal void ResetFeedbackEffect(SensorArea area)
        {
            var bit = 1UL << (int)area;
            if ((_active & bit) != 0)
            {
                _active &= ~bit;
                _sprites[(int)area].Hide();
            }
        }

        /// <summary>Samples the same Unity clip at every active contact.</summary>
        internal void Update()
        {
            var pending = _active;
            while (pending != 0)
            {
                var index = System.Numerics.BitOperations.TrailingZeroCount(pending);
                pending &= pending - 1;
                var frame = new ClipFrame((float)(MajTimeline.Time - _starts[index]).TotalSeconds, _rate, _scales.Length);
                if (frame.Index >= _scales.Length)
                {
                    ResetFeedbackEffect((SensorArea)index);
                    continue;
                }
                var sprite = _sprites[index];
                sprite.Scale = _scales[frame.Index].Lerp(_scales[frame.Next], frame.Weight) * 0.5f;
                sprite.SelfModulate = _colors[frame.Index].Lerp(_colors[frame.Next], frame.Weight);
                sprite.Show();
            }
        }
    }
}
