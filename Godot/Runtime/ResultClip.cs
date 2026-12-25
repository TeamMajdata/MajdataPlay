#nullable enable
using Godot;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Samples one grade or slide result animation of the source displayers.</summary>
    internal sealed class ResultClip
    {
        /// <summary>Bit of the grade or slide renderer in the visibility samples.</summary>
        private const int SpriteBit = 1;

        /// <summary>Bit of the break highlight renderer in the visibility samples.</summary>
        private const int ShineBit = 2;

        /// <summary>Samples per second.</summary>
        private readonly float _rate;

        /// <summary>Scale, alpha, highlight alpha and brightness of each sample.</summary>
        private readonly Vector4[] _frames;

        /// <summary>Enabled renderers from each sample until the next one. Unity never interpolates these switches.</summary>
        private readonly int[] _visible;

        /// <summary>Loads the samples kept on the converted Notes node.</summary>
        /// <param name="field">The converted note canvas.</param>
        /// <param name="name">Key of the source animation.</param>
        /// <exception cref="InvalidOperationException">The arrays are inconsistent.</exception>
        internal ResultClip(Node field, string name)
        {
            _rate = field.GetMeta(name + "_rate").AsSingle();
            _frames = field.GetMeta(name + "_frames").AsVector4Array();
            _visible = field.GetMeta(name + "_visible").AsInt32Array();
            if (_frames.Length == 0 || _visible.Length != _frames.Length || _rate <= 0)
            {
                throw new InvalidOperationException($"Unexpected samples in Unity clip {name}.");
            }
        }

        /// <summary>Evaluates the continuous curves between two samples and applies the renderer switches.</summary>
        /// <param name="elapsed">Clip time in seconds.</param>
        /// <param name="sample">Scale, visible alpha, visible highlight alpha and brightness.</param>
        /// <returns>False after the last sample.</returns>
        internal bool TrySample(float elapsed, out Vector4 sample)
        {
            var frame = new ClipFrame(elapsed, _rate, _frames.Length);
            if (frame.Index >= _frames.Length)
            {
                sample = default;
                return false;
            }
            sample = _frames[frame.Index].Lerp(_frames[frame.Next], frame.Weight);
            var visible = _visible[frame.Index];
            if ((visible & SpriteBit) == 0)
            {
                sample.Y = 0f;
            }
            if ((visible & ShineBit) == 0)
            {
                sample.Z = 0f;
            }
            return true;
        }
    }
}
