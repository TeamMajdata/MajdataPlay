#nullable enable
using Godot;
using MajdataPlay.Buffers;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using System;

namespace MajdataPlay.GodotPlayer
{
    /// <summary>Holds the canvas parameters written by the original slide and Wi-Fi behaviours.</summary>
    internal sealed class SlidePlayback : IDisposable
    {
        /// <summary>Gets the original controller that owns the chart geometry and sensor queues.</summary>
        internal SlideBase Behaviour { get; }

        /// <summary>Original renderer entries used by the shared bar visibility and material callbacks.</summary>
        internal PooledList<NoteSprite> Bars { get; } = new();

        /// <summary>Gets the selected star skin and material, common to all three Wi-Fi branches.</summary>
        internal NoteSprite Star { get; } = new();

        /// <summary>Gets or sets the original result component selected for this path.</summary>
        internal SlideOK? Result { get; set; }

        /// <summary>Gets the star's alpha during the head animation.</summary>
        internal float StarAlpha { get; private set; }

        /// <summary>Gets the classic or modern scale chosen by the source behaviour.</summary>
        internal float StarScale { get; private set; }

        /// <summary>Gets or sets the star's traveled fraction on the current path.</summary>
        internal float Progress { get; set; }

        /// <summary>Connects the controller to renderer data before the source loader initializes it.</summary>
        /// <param name="behaviour">Single-track or Wi-Fi controller.</param>
        internal SlidePlayback(SlideBase behaviour)
        {
            Behaviour = behaviour;
        }

        /// <summary>Receives the original sprite renderer alpha and uniform transform scale.</summary>
        /// <param name="alpha">Alpha of the source sprite.</param>
        /// <param name="scale">Uniform scale of the star.</param>
        internal void ShowStar(float alpha, float scale)
        {
            Star.enabled = true;
            StarAlpha = alpha;
            StarScale = scale;
        }

        /// <summary>Reports the same world-space arrow centers used by the converted canvas.</summary>
        /// <returns>The 3D positions on the Unity input plane, in controller order.</returns>
        internal Vector3[] CaptureArrowPositions()
        {
            var result = new Vector3[Bars.Count];
            for (var i = 0; i < result.Length; i++)
            {
                result[i] = Bars[i].localPosition;
            }
            return result;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            Behaviour.Dispose();
            Bars.Dispose();
        }
    }
}
