using MajdataPlay.Scenes.Game.Notes;
using MajdataPlay.Scenes.Game.Notes.Behaviours;
using MajdataPlay.Scenes.Game.Notes.Slide;
#if GODOT
using Quaternion = Godot.Quaternion;
#else
using UnityEngine;
#endif

#nullable enable
namespace MajdataPlay.Tests.Game.Notes.PlayMode.Doubles
{
    /// <summary>
    /// A minimal slide that can act as the parent of a connection slide part.
    /// </summary>
    internal sealed class ProbeConnectableSlide : SlideBase, IConnectableSlide
    {
        /// <summary>Gets the rotation of the star at the end of this slide.</summary>
#if GODOT
        public Quaternion FinalStarAngle => Quaternion.Identity;
#else
        public Quaternion FinalStarAngle => Quaternion.identity;
#endif

        /// <summary>Marks the slide as initialized.</summary>
        public override void Init()
        {
            State = NoteStatus.Inited;
        }

        /// <summary>Ends the slide through the shared slide end logic.</summary>
        void IConnectableSlide.End()
        {
            End();
        }

#if !GODOT
        /// <summary>Does nothing; the probe has no skin.</summary>
        protected override void LoadSkin()
        {
        }
#endif
#if GODOT
        /// <inheritdoc/>
        internal override void OnPreUpdate()
        {
        }

        /// <inheritdoc/>
        internal override void OnUpdate()
        {
        }

        /// <inheritdoc/>
        public override void Dispose()
        {
        }
#endif
    }
}
